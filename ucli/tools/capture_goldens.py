"""Capture golden stdout for every command in tests/live/goldens/commands.toml from a live Editor.

The goldens are the behaviour reference for ucli's own bridge, so they must be captured on the MCP for Unity path,
i.e. with a ucli that still talks to MCP for Unity (the `Dev` branch, before the own bridge). Point `--ucli-path`
at such a checkout once the working tree has moved on:

    git worktree add ../ucli-dev Dev
    python tools/capture_goldens.py --project D:/UnityProject/DailyCooking/DailyCooking --name dailycooking \
        --ucli-path ../ucli-dev/ucli

Every command runs twice per pass (default and `--json`) and the whole list runs in two passes. Pass 1 is written
as the golden (`<out>/<name>/<group>/<command>.txt|.json`, `_index.json` with argv and exit codes); values that
differ between the passes are written to `<out>/<name>/_volatile_proposed.toml` for review. Each pass builds a
fresh temp scene + `Assets/__ucli_golden/` (the `[setup]` steps), runs the commands, then reopens the scene that was
open before and deletes the scratch folder. The project's `git status` is checked before and after.
"""
from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
import time
import tomllib
from dataclasses import dataclass, field
from pathlib import Path

PACKAGE_ROOT = Path(__file__).resolve().parents[1]
DEFAULT_COMMANDS = PACKAGE_ROOT / "tests" / "live" / "goldens" / "commands.toml"
DEFAULT_OUT = PACKAGE_ROOT / "tests" / "live" / "goldens"
SETUP_KINDS = ("none", "temp_scene", "temp_assets")
STEP_TIMEOUT_SECONDS = 180
INSTANCE_ID = re.compile(r"\{id:([^}]+)\}")

sys.path.insert(0, str(PACKAGE_ROOT / "tests" / "live"))
from json_compare import leaf_differences  # noqa: E402  (a sibling test helper, not part of the ucli package)


@dataclass
class Command:
    id: str
    argv: list[str]
    setup: str = "none"
    variant: str | None = None
    before: list[list[str]] = field(default_factory=list)
    after: list[list[str]] = field(default_factory=list)
    projects: list[str] | None = None
    timeout: float | None = None

    @property
    def golden_stem(self) -> str:
        group, _, name = self.id.partition(".")
        stem = name or group
        return f"{group}/{stem}@{self.variant}" if self.variant else f"{group}/{stem}"


@dataclass
class Capture:
    text: str
    text_exit: int
    json_text: str
    json_exit: int


@dataclass
class Catalog:
    commands: list[Command]
    setup: list[list[str]]
    scratch: str
    skipped: dict[str, str]


def load_catalog(path: Path) -> Catalog:
    raw = tomllib.loads(path.read_text(encoding="utf-8"))
    commands = [Command(**entry) for entry in raw.get("command", [])]
    for command in commands:
        if command.setup not in SETUP_KINDS:
            raise ValueError(f"{command.id}: setup must be one of {SETUP_KINDS}, not {command.setup!r}")
    return Catalog(commands, raw["setup"]["steps"], raw["settings"]["scratch"], raw.get("skipped", {}))


class Ucli:
    """Runs the ucli CLI in a subprocess against one project (so a Dev checkout can be used via PYTHONPATH)."""

    def __init__(self, project: Path, ucli_path: Path | None):
        self.project = project
        self.env = dict(os.environ)
        if ucli_path is not None:
            self.env["PYTHONPATH"] = str(ucli_path) + os.pathsep + self.env.get("PYTHONPATH", "")

    def run(self, argv: list[str], timeout: float | None = None) -> tuple[int, str]:
        command = [sys.executable, "-m", "ucli.cli", "--project", str(self.project), *self._resolved(argv)]
        try:
            done = subprocess.run(command, capture_output=True, env=self.env, cwd=PACKAGE_ROOT,
                                  timeout=timeout or STEP_TIMEOUT_SECONDS)
        except subprocess.TimeoutExpired:
            return -1, f"<capture timed out after {timeout or STEP_TIMEOUT_SECONDS}s>\n"
        return done.returncode, done.stdout.decode("utf-8", errors="replace").replace("\r\n", "\n")

    def _resolved(self, argv: list[str]) -> list[str]:
        return [INSTANCE_ID.sub(lambda match: self.instance_id(match.group(1)), word) for word in argv]

    def instance_id(self, name: str) -> str:
        """`{id:Name}`: the instance id of the scratch scene's GameObject `Name` (they differ on every run)."""
        code, out = self.run(["--json", "go", "find", name])
        try:
            return str(json.loads(out)[0]["instanceID"])
        except (ValueError, LookupError, TypeError):
            raise SystemExit(f"{{id:{name}}}: no GameObject found (exit {code}): {out.strip()[:200]}") from None

    def step(self, argv: list[str]) -> None:
        code, out = self.run(argv)
        if code != 0:
            print(f"  step {' '.join(argv)} -> exit {code}: {out.strip()[:200]}", file=sys.stderr)


def run_pass(ucli: Ucli, catalog: Catalog, commands: list[Command]) -> dict[str, Capture]:
    original_scene = active_scene_path(ucli)
    captures: dict[str, Capture] = {}
    try:
        for step in catalog.setup:
            ucli.step(step)
        for index, command in enumerate(commands, 1):
            print(f"  [{index}/{len(commands)}] {command.id}{'@' + command.variant if command.variant else ''}",
                  file=sys.stderr)
            captures[command.golden_stem] = capture_command(ucli, command)
    finally:
        tear_down(ucli, catalog, original_scene)
    return captures


def capture_command(ucli: Ucli, command: Command) -> Capture:
    text_exit, text = invoke(ucli, command, [])
    json_exit, json_text = invoke(ucli, command, ["--json"])
    return Capture(text, text_exit, json_text, json_exit)


def invoke(ucli: Ucli, command: Command, extra: list[str]) -> tuple[int, str]:
    for step in command.before:
        ucli.step(step)
    try:
        return ucli.run([*extra, *command.argv], command.timeout)
    finally:
        for step in command.after:
            ucli.step(step)


def active_scene_path(ucli: Ucli) -> str:
    code, out = ucli.run(["--json", "scene", "active"])
    if code != 0:
        raise SystemExit(f"cannot read the active scene: {out.strip()}")
    return json.loads(out)["path"]


def tear_down(ucli: Ucli, catalog: Catalog, original_scene: str) -> None:
    """Back to the scene that was open before. Only a scene inside the scratch folder is ever saved."""
    ucli.step(["prefab", "close", "--save"])
    active = active_scene_path(ucli)
    if active != original_scene:
        if active.startswith(catalog.scratch + "/"):
            ucli.step(["scene", "save"])
        ucli.step(["scene", "load", original_scene])
    ucli.step(["asset", "delete", catalog.scratch])


def git_status(project: Path) -> str:
    done = subprocess.run(["git", "status", "--porcelain"], cwd=project, capture_output=True, text=True)
    return done.stdout


def write_goldens(out: Path, captures: dict[str, Capture], commands: list[Command], meta: dict) -> None:
    """Writes one .txt/.json pair per command and merges them into `_index.json` (a partial run keeps the rest)."""
    index_path = out / "_index.json"
    index = json.loads(index_path.read_text(encoding="utf-8")) if index_path.exists() else {"runs": [], "commands": {}}
    index["runs"].append(meta)
    by_stem = {command.golden_stem: command for command in commands}
    for stem, capture in captures.items():
        target = out / stem
        target.parent.mkdir(parents=True, exist_ok=True)
        target.with_name(target.name + ".txt").write_text(capture.text, encoding="utf-8", newline="\n")
        target.with_name(target.name + ".json").write_text(capture.json_text, encoding="utf-8", newline="\n")
        index["commands"][stem] = {"id": by_stem[stem].id, "argv": by_stem[stem].argv,
                                   "exit": capture.text_exit, "json_exit": capture.json_exit}
    index["commands"] = dict(sorted(index["commands"].items()))
    index_path.write_text(json.dumps(index, indent=1, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


def volatile_proposal(first: dict[str, Capture], second: dict[str, Capture], commands: list[Command],
                      earlier: Path) -> str:
    """TOML: `[json]` command id -> JSON paths whose values differed; `[text]` command id -> differing lines.
    Entries of an `earlier` proposal for commands not captured this time are kept."""
    previous = tomllib.loads(earlier.read_text(encoding="utf-8")) if earlier.exists() else {}
    captured = {f"{command.id}@{command.variant}" if command.variant else command.id for command in commands}
    json_paths: dict[str, set[str]] = {key: set(paths) for key, paths in previous.get("json", {}).items()
                                       if key not in captured}
    text_lines: dict[str, list[str]] = {key: found for key, found in previous.get("text", {}).items()
                                        if key not in captured}
    ids = {command.golden_stem: command.id for command in commands}
    for stem, capture in first.items():
        other = second.get(stem)
        if other is None:
            continue
        key = ids[stem] if "@" not in stem else f"{ids[stem]}@{stem.split('@', 1)[1]}"
        paths = _json_paths_that_differ(capture.json_text, other.json_text)
        if paths:
            json_paths.setdefault(key, set()).update(paths)
        if capture.text != other.text:
            text_lines[key] = _differing_lines(capture.text, other.text)
    lines = ["# Proposed from the run-twice diff; review before trusting it.", "", "[json]"]
    lines += [f'"{key}" = {json.dumps(sorted(paths))}' for key, paths in sorted(json_paths.items())]
    lines += ["", "[text]"]
    lines += [f'"{key}" = {json.dumps(found, ensure_ascii=False)}' for key, found in sorted(text_lines.items())]
    return "\n".join(lines) + "\n"


def _json_paths_that_differ(first: str, second: str) -> set[str]:
    try:
        left, right = json.loads(first), json.loads(second)
    except ValueError:
        return set()
    return {re.sub(r"\[\d+\]", "[*]", path) for path in leaf_differences(left, right)}


def _differing_lines(first: str, second: str, limit: int = 3) -> list[str]:
    pairs = [(a, b) for a, b in zip(first.splitlines(), second.splitlines()) if a != b]
    return [a[:120] for a, _ in pairs[:limit]] or ["<line count differs>"]


def uncovered(catalog: Catalog) -> list[str]:
    """Wire types of the ucli commands that reach the Editor but have neither a catalog entry nor a skip reason."""
    sys.path.insert(0, str(PACKAGE_ROOT))
    from ucli import registry
    from ucli.groups import load_all

    load_all()
    known = {command.id for command in catalog.commands} | set(catalog.skipped)
    bridge_ids = {f"{spec.group}.{spec.name}" if spec.name else spec.group
                  for group in registry.groups() for spec in registry.specs_of(group) if spec.route == "bridge"}
    return sorted(bridge_ids - known)


def selected(commands: list[Command], project_name: str, groups: set[str] | None) -> list[Command]:
    chosen = []
    for command in commands:
        if command.projects is not None and project_name not in command.projects:
            continue
        if groups and command.id.split(".", 1)[0] not in groups:
            continue
        chosen.append(command)
    return chosen


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--project", required=True, type=Path, help="Unity project root (its Editor must be open)")
    parser.add_argument("--name", required=True, help="golden folder name, e.g. atlantis or dailycooking")
    parser.add_argument("--commands", type=Path, default=DEFAULT_COMMANDS)
    parser.add_argument("--out", type=Path, default=DEFAULT_OUT)
    parser.add_argument("--ucli-path", type=Path, help="folder holding the `ucli` package to run (a Dev checkout)")
    parser.add_argument("--groups", help="comma-separated groups to capture (default: all)")
    parser.add_argument("--passes", type=int, default=2, help="2 = run twice and propose volatile values")
    parser.add_argument("--coverage", action="store_true", help="list bridge commands with no entry and exit")
    args = parser.parse_args(argv)

    catalog = load_catalog(args.commands)
    if args.coverage:
        print("\n".join(uncovered(catalog)))
        return 0
    groups = set(args.groups.split(",")) if args.groups else None
    commands = selected(catalog.commands, args.name, groups)
    ucli = Ucli(args.project.resolve(), args.ucli_path.resolve() if args.ucli_path else None)
    status_before = git_status(args.project)
    started = time.time()
    passes = []
    for number in range(1, args.passes + 1):
        print(f"pass {number}: {len(commands)} commands", file=sys.stderr)
        passes.append(run_pass(ucli, catalog, commands))
    out = args.out / args.name
    meta = {"captured_unix": int(started), "commands": len(commands), "groups": sorted(groups) if groups else "all",
            "passes": args.passes}
    write_goldens(out, passes[0], commands, meta)
    if len(passes) > 1:
        proposal_path = out / "_volatile_proposed.toml"
        proposal_path.write_text(volatile_proposal(passes[0], passes[1], commands, proposal_path),
                                 encoding="utf-8", newline="\n")
    status_after = git_status(args.project)
    if status_after != status_before:
        print("WARNING: the project's git status changed:\n" + status_after, file=sys.stderr)
        return 1
    print(f"captured {len(commands)} commands in {time.time() - started:.0f}s; git status unchanged", file=sys.stderr)
    return 0


if __name__ == "__main__":
    sys.exit(main())
