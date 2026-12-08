"""Run commands against ucli's own bridge and compare their stdout with the committed goldens.

The goldens were captured on the MCP for Unity path (tools/capture_goldens.py). The Editor's fixtures (the golden scene,
`[setup]` in commands.toml) are built through a ucli that can still do that (`--setup-ucli-path`, a checkout at the capture
commit); the command under test then runs with THIS checkout, through ucli's own bridge, in the same golden state. Text and
`--json` output are each compared under tests/live/goldens/volatile.toml, and the exit code against `_index.json`.

    python tools/compare_goldens.py --project D:/UnityProject/ai-source-client-2025 --name atlantis \
        --setup-ucli-path <checkout at the capture commit>/ucli [--ids reflect.search,get] [--groups console]

Exit 0 when at least one command was compared and every compared command matches; 1 when one differs (the differences
are printed), when nothing was compared (a wrong --ids/--groups filter, or every selected command exempted by
--prelude), or when the run left the game repo different from how it found it (`git status` and file contents,
tests/live/repo_guard.py). The commands `--prelude` exempts are listed: they are run, never compared.
"""
from __future__ import annotations

import argparse
import json
import sys
import time
import tomllib
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import capture_goldens as capture  # noqa: E402
from capture_goldens import FORMS, GOLDENS_DIR, CaptureRunner, load_catalog, selected  # noqa: E402
from tests.live import editor_hygiene, repo_guard  # noqa: E402
from tests.live.golden_state import Ucli  # noqa: E402
from tests.live.json_compare import BRIDGE_PORTS, RunWindow  # noqa: E402


class CompareRunner(CaptureRunner):
    """Sets the Editor up with `self.ucli` (the MCP path) and runs each command under test with `self.own`."""

    def __init__(self, setup_ucli: Ucli, own: Ucli, catalog, project_name: str, prelude: set[str]):
        super().__init__(setup_ucli, catalog, project_name)
        self.own = own
        self.prelude = prelude

    def invoke(self, command, form):
        for step in command.before:
            self.ucli.step(self.resolved(step, form))
        since = capture._now_ms()
        runner = self.ucli if command.key in self.prelude else self.own
        try:
            code, out = runner.run([*FORMS[form], *self.resolved(command.argv, form)], command.timeout)
            return code, out, RunWindow(since, capture._now_ms(), capture.MCP_SKEW_MS)
        finally:
            for step in command.after:
                self.ucli.step(self.resolved(step, form))


def differences(stem: str, command, got: capture.Capture, golden_dir: Path, index: dict, rules: dict) -> list[str]:
    expected_exit = index["commands"][stem]
    found = []
    for form, exit_key, actual, actual_exit, window in (
            ("text", "exit", got.text, got.text_exit, got.text_window),
            ("json", "json_exit", got.json_text, got.json_exit, got.json_window)):
        if actual_exit != expected_exit[exit_key]:
            found.append(f"{form}: exit {actual_exit}, golden {expected_exit[exit_key]}")
        golden = (golden_dir / f"{stem}.{'txt' if form == 'text' else 'json'}").read_text(encoding="utf-8")
        check = capture.check_text if form == "text" else capture.check_json
        # The output under test comes from OUR bridge: its `port` leaves are in 6500-6599, not MCP's 6400-6499.
        found += [f"{form}: {line}" for line in check(golden, actual, command.key, rules, window, ports=BRIDGE_PORTS)]
    return found


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--project", type=Path, required=True)
    parser.add_argument("--name", required=True, help="golden folder name: atlantis or dailycooking")
    parser.add_argument("--setup-ucli-path", type=Path, required=True,
                        help="folder holding a `ucli` package that can build the fixtures (a checkout at the capture commit)")
    parser.add_argument("--groups", help="comma-separated groups to compare (default: all)")
    parser.add_argument("--ids", help="comma-separated command ids (or id@variant)")
    parser.add_argument("--prelude", default="", help="comma-separated commands that set state up (run, not compared)")
    args = parser.parse_args(argv)

    catalog = load_catalog(capture.DEFAULT_COMMANDS)
    rules = tomllib.loads(capture.DEFAULT_RULES.read_text(encoding="utf-8"))
    groups = set(args.groups.split(",")) if args.groups else None
    ids = set(args.ids.split(",")) if args.ids else None
    prelude = set(filter(None, args.prelude.split(",")))
    wanted = None if ids is None else ids | prelude
    commands = selected(catalog.commands, args.name, groups, wanted, catalog.skipped_in.get(args.name))
    if all(command.key in prelude for command in commands):
        exempt = ", ".join(command.key for command in commands) or "none selected"
        print(f"FAILED: nothing would be compared (no command matched --groups/--ids, or --prelude exempts all of "
              f"them: {exempt}); the Editor was not touched")
        return 1
    project = args.project.resolve()
    runner = CompareRunner(Ucli(project, args.setup_ucli_path.resolve()), Ucli(project, None), catalog, args.name, prelude)
    golden_dir = GOLDENS_DIR / args.name
    index = json.loads((golden_dir / "_index.json").read_text(encoding="utf-8"))
    started = time.time()
    repo_before = repo_guard.snapshot(project)
    ui_toolkit_existed = editor_hygiene.ui_toolkit_present(project)
    try:
        got = runner.run_pass(commands, with_setup=True)
    finally:  # uitk commands make Unity add Assets/UI Toolkit; a run that did not find it removes it
        editor_hygiene.remove_ui_toolkit_if_new(runner.own, project, ui_toolkit_existed)
    failed = 0
    exempt = [command.key for command in commands if command.key in prelude]
    commands = [command for command in commands if command.key not in prelude]
    if exempt:
        print(f"NOT COMPARED (--prelude, run only): {', '.join(exempt)}")
    for command in commands:
        problems = differences(command.golden_stem, command, got[command.golden_stem], golden_dir, index, rules)
        failed += bool(problems)
        print(f"{'FAIL' if problems else 'ok  '} {command.key}")
        for line in problems:
            print(f"     {line}")
    print(f"{len(commands) - failed}/{len(commands)} match the {args.name} goldens ({time.time() - started:.0f}s)")
    try:
        repo_guard.assert_unchanged(repo_before, project)
    except repo_guard.RepoChanged as changed:
        print(f"FAILED: {changed}")
        return 1
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
