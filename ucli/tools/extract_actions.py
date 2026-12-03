"""Extract the wire actions of the MCP for Unity tools from their C# sources.

Writes tests/fixtures/tool_actions.json: {tool name: [wire action, ...]} for the tools behind the
Slice 3 groups. The test suite asserts every entry is reachable by a spec, so regenerate this file
whenever the bridge package is upgraded:

    python tools/extract_actions.py [--source DIR] [--out FILE] [--params-out FILE]

It also writes tests/fixtures/tool_params.json: the package hash and, per tool, the parameter keys the
tool reads, so the tests can check every spec's wire keys (see `tool_param_keys`).

Rules, all derived from the C# source:
- A tool's file is found through its `[McpForUnityTool("name")]` attribute, searched across the
  whole Editor/Tools tree.
- Only the owning file's action dispatch counts: `case "..."` labels inside `switch (action...)`
  blocks, plus the string entries of a `ValidActions` collection. Other switches (property names,
  compiler names, sub-op names inside helper files) are not wire actions.
- Dispatch methods that strip a prefix (ManageVFX `particle_`, ManageAnimation `clip_`, ...) prefix
  their cases, because that is the wire action the bridge receives.
"""
from __future__ import annotations

import argparse
import os
import json
import re
from pathlib import Path

def default_source() -> Path | None:
    """MCP for Unity's Editor/Tools folder in the PackageCache of the project named by UCLI_PROJECT (or the cwd)."""
    root = Path(os.environ.get("UCLI_PROJECT") or Path.cwd())
    matches = sorted(root.glob("Library/PackageCache/com.coplaydev.unity-mcp@*/Editor/Tools"))
    return matches[-1] if matches else None
DEFAULT_OUT = Path(__file__).resolve().parent.parent / "tests" / "fixtures" / "tool_actions.json"

DEFAULT_PARAMS_OUT = DEFAULT_OUT.with_name("tool_params.json")

# The tools behind the Slice 3 groups (tool name -> kept for the fixture).
IN_SCOPE_TOOLS = (
    "manage_scriptable_object", "manage_material", "manage_shader", "manage_texture", "manage_animation",
    "manage_camera", "manage_graphics", "manage_physics", "manage_vfx", "manage_ui", "manage_probuilder",
    "manage_profiler", "manage_packages", "manage_build", "unity_reflect",
    "generate_audio", "generate_image", "generate_model", "import_model", "import_model_file",
)

# Files a tool reads its parameters in, besides its own file. A tool whose file sits in a folder of its own
# (Vfx/, Physics/, ...) also owns every other file of that folder; AssetGen/ is shared by five tools, so it is
# listed explicitly. Paths are relative to the Editor/ folder.
EXTRA_PARAM_FILES = {
    "manage_material": ("Helpers/MaterialOps.cs", "Helpers/RendererHelpers.cs"),
    "manage_texture": ("Helpers/TextureOps.cs",),
    "manage_camera": ("Tools/ManageScene.cs",),  # screenshot actions hand the params to ManageScene.HandleCommand
    "manage_components": ("Helpers/ComponentOps.cs",),
    "manage_build": ("Tools/Build/*.cs",),
    "manage_script": ("Tools/ManageScript*.cs",),
    "generate_audio": ("Tools/AssetGen/AssetGenToolHelpers.cs",),
    "generate_image": ("Tools/AssetGen/AssetGenToolHelpers.cs",),
    "generate_model": ("Tools/AssetGen/AssetGenToolHelpers.cs",),
    "import_model": ("Tools/AssetGen/AssetGenToolHelpers.cs",),
    "import_model_file": ("Tools/AssetGen/AssetGenToolHelpers.cs",),
}
SHARED_FOLDERS = ("AssetGen",)

# Dispatch method -> wire-action prefix the method strips before it switches on the action.
PREFIX_BY_METHOD = {
    "manage_vfx": {"HandleParticleSystemAction": "particle_", "HandleVFXGraphAction": "vfx_",
                   "HandleLineRendererAction": "line_", "HandleTrailRendererAction": "trail_"},
    "manage_animation": {"HandleAnimatorAction": "animator_", "HandleControllerAction": "controller_",
                         "HandleClipAction": "clip_"},
}

TOOL_ATTRIBUTE = re.compile(r'McpForUnityTool\("([^"]+)"')
METHOD_HEADER = re.compile(r"\b(?:public|private|internal)\s+static\s+[\w<>\[\],\s]+?\s(\w+)\s*\(")
SWITCH_HEADER = re.compile(r"\bswitch\s*\((.*)\)")
CASE_LABEL = re.compile(r'\bcase\s+"([^"]*)"\s*:')
ACTION_SUBJECT = re.compile(r"^action\b")
VALID_ACTIONS_BLOCK = re.compile(r"ValidActions\s*=[^{;]*\{(.*?)\}\s*;", re.DOTALL)
LINE_COMMENT = re.compile(r"//[^\n]*")
STRING_LITERAL = re.compile(r'"([^"]*)"')


# Parameter reads. `exact` keys are looked up verbatim (`@params["k"]`, `.Value<T>("k")`, ...); `normalised`
# keys go through ToolParams, which also accepts the snake_case / camelCase spelling of the key.
INDEXER_READ = re.compile(r'\[\s*"([A-Za-z_][\w]*)"\s*\](?!\s*=[^=])')
LOOKUP_READ = re.compile(r'\.(?:Value<[^>]*>|ContainsKey|TryGetValue|Property|GetValue)\(\s*"([A-Za-z_]\w*)"')
TOOLPARAMS_READ = re.compile(
    r'\.(?:Get|GetInt|GetFloat|GetBool|GetRaw|GetRequired|GetStringArray|Has|GetNullableBool)\(\s*"([A-Za-z_]\w*)"')
BLOCK_COMMENT = re.compile(r"/\*.*?\*/", re.DOTALL)
PACKAGE_FOLDER = re.compile(r"com\.coplaydev\.unity-mcp@(\w+)")


def find_tool_files(source: Path, wanted: tuple[str, ...]) -> dict[str, Path]:
    """Map each wanted tool name to the file carrying its McpForUnityTool attribute."""
    found: dict[str, Path] = {}
    for path in sorted(source.rglob("*.cs")):
        for name in TOOL_ATTRIBUTE.findall(path.read_text(encoding="utf-8")):
            if name in wanted:
                found[name] = path
    missing = set(wanted) - set(found)
    if missing:
        raise SystemExit(f"no McpForUnityTool attribute found for: {', '.join(sorted(missing))}")
    return found


def switch_actions(lines: list[str], prefix_by_method: dict[str, str]) -> set[str]:
    """Wire actions from `case` labels under a `switch (action...)` header, prefixed per method."""
    actions: set[str] = set()
    subject = ""
    method = ""
    for line in lines:
        if (header := METHOD_HEADER.search(line)):
            method = header.group(1)
        if (switch := SWITCH_HEADER.search(line)):
            subject = switch.group(1).strip()
        if not ACTION_SUBJECT.match(subject):
            continue
        prefix = prefix_by_method.get(method, "")
        for label in CASE_LABEL.findall(line):
            if label:
                actions.add(prefix + label)
    return actions


def valid_actions(text: str) -> set[str]:
    """String entries of a `ValidActions` collection initializer, if the file declares one."""
    actions: set[str] = set()
    for block in VALID_ACTIONS_BLOCK.findall(text):
        actions.update(s for s in STRING_LITERAL.findall(LINE_COMMENT.sub("", block)) if s)
    return actions


def extract(source: Path, wanted: tuple[str, ...] = IN_SCOPE_TOOLS) -> dict[str, list[str]]:
    result: dict[str, list[str]] = {}
    for tool, path in find_tool_files(source, wanted).items():
        text = path.read_text(encoding="utf-8")
        actions = switch_actions(text.splitlines(), PREFIX_BY_METHOD.get(tool, {})) | valid_actions(text)
        result[tool] = sorted(actions)
    return dict(sorted(result.items()))


def source_without_comments(path: Path) -> str:
    return LINE_COMMENT.sub("", BLOCK_COMMENT.sub("", path.read_text(encoding="utf-8")))


def param_files(editor: Path, tool: str, owner: Path) -> set[Path]:
    """Every file whose parameter reads belong to the tool: its own, its private folder, its helpers."""
    files = {owner}
    tools_root = editor / "Tools"
    if owner.parent != tools_root and owner.parent.name not in SHARED_FOLDERS:
        files.update(owner.parent.rglob("*.cs"))
    for pattern in EXTRA_PARAM_FILES.get(tool, ()):
        files.update(editor.glob(pattern))
    return files


def read_keys(files: set[Path]) -> dict[str, list[str]]:
    exact: set[str] = set()
    normalised: set[str] = set()
    for path in files:
        text = source_without_comments(path)
        exact.update(INDEXER_READ.findall(text))
        exact.update(LOOKUP_READ.findall(text))
        normalised.update(TOOLPARAMS_READ.findall(text))
    return {"exact": sorted(exact), "normalised": sorted(normalised)}


def tool_param_keys(source: Path) -> dict[str, dict[str, list[str]]]:
    """Per tool (every [McpForUnityTool] in the source): the parameter keys its files read."""
    editor = source.parent
    owners: dict[str, Path] = {}
    for path in sorted(source.rglob("*.cs")):
        for name in TOOL_ATTRIBUTE.findall(path.read_text(encoding="utf-8")):
            owners[name] = path
    return {tool: read_keys(param_files(editor, tool, owner)) for tool, owner in sorted(owners.items())}


def package_hash(source: Path) -> str:
    folder = PACKAGE_FOLDER.search(str(source).replace("\\", "/"))
    if not folder:
        raise SystemExit(f"cannot read the package hash from the source path: {source}")
    return folder.group(1)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    parser.add_argument("--source", type=Path, default=None,
                        help="MCP for Unity Editor/Tools folder (default: found under UCLI_PROJECT or the cwd)")
    parser.add_argument("--out", type=Path, default=DEFAULT_OUT, help="fixture to write")
    parser.add_argument("--params-out", type=Path, default=DEFAULT_PARAMS_OUT, help="parameter-key fixture to write")
    args = parser.parse_args(argv)
    args.source = args.source or default_source()
    if args.source is None:
        parser.error("no MCP for Unity package found: pass --source or set UCLI_PROJECT to a Unity project")
    result = extract(args.source)
    params = {"package_hash": package_hash(args.source), "tools": tool_param_keys(args.source)}
    args.params_out.write_text(json.dumps(params, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    total = sum(len(actions) for actions in result.values())
    print(f"wrote {args.out}: {len(result)} tools, {total} actions")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
