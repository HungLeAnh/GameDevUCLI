"""Capture golden stdout for every command in tests/live/goldens/commands.toml from a live Editor.

The goldens are the behaviour reference for ucli's own bridge, so they must be captured on the MCP for Unity path,
i.e. with a ucli that still talks to MCP for Unity (the `Dev` branch, before the own bridge). Point `--ucli-path`
at such a checkout:

    git worktree add <scratch>/ucli-dev f382ee8
    python tools/capture_goldens.py --project D:/UnityProject/DailyCooking/DailyCooking --name dailycooking \
        --ucli-path <scratch>/ucli-dev/ucli

A pass is two runs of the command list, one per output form (default text, then `--json`), each from the same
fixed golden state (`tests/live/golden_state.py`): the golden scene with its fixed GUID, then the `[setup]` steps
(fixtures in that scene and in `Assets/__ucli_golden/`), then the commands in order, then the scene that was open
before is reopened and the scratch folder deleted. So a command that changes what a later one reads (add a state,
then list states) sees the same thing in both forms. `{form}` in an argv becomes `text` or `json`: MCP for Unity
refuses to create an asset at a path that was deleted earlier in the same Editor session (it asks
`AssetPathToGUID`, which remembers deleted paths), so a command that creates and deletes an asset uses a per-form
path. For the same reason, `--restart` restarts the Editor before every pass, so each pass starts from a fresh
asset database (only for a project that may be restarted). `{goldens}` in an argv becomes the absolute goldens
folder (the runner's working directory is the `--ucli-path` checkout). Commands marked `last` (they change Editor-wide state, e.g. `test.run` sets the last test run) run after
both passes. A command with `layout = "default"` runs in Unity's Default window layout; the developer's layout is
saved before the run and put back after it.

Pass 1 is written as the golden (`<out>/<name>/<group>/<command>.txt|.json`, `_index.json` with argv and exit
codes). Pass 2 is then checked against pass 1 with the reviewed rule table (`tests/live/goldens/volatile.toml`,
through `json_compare.compare` with each invocation's time window): every remaining difference is written to
`<out>/<name>/_rule_check.txt` (merged with earlier runs' lines for commands not captured this time). The project's
`git status` and the content of every file it lists are checked before and after (tests/live/repo_guard.py): a run that
leaves the game repo different fails. A command in `[single_pass_in.<name>]` runs in pass 1 only; the report
explains it with its reason instead of checking it.
"""
from __future__ import annotations

import argparse
import json
import re
import sys
import tempfile
import time
import tomllib
from dataclasses import dataclass, field
from pathlib import Path
from typing import Collection, Mapping

PACKAGE_ROOT = Path(__file__).resolve().parents[1]
GOLDENS_DIR = PACKAGE_ROOT / "tests" / "live" / "goldens"
DEFAULT_COMMANDS = GOLDENS_DIR / "commands.toml"
DEFAULT_RULES = GOLDENS_DIR / "volatile.toml"
DEFAULT_OUT = GOLDENS_DIR
SETUP_KINDS = ("none", "temp_scene", "temp_assets")
LAYOUTS = (None, "default")
INSTANCE_ID = re.compile(r"\{id:([^}]+)\}")
FORMS = {"text": [], "json": ["--json"]}
READY_TIMEOUT_SECONDS = 900
SETTLE_POLL_SECONDS = 3
SETUP_ATTEMPTS = 3
FOCUS_SETTLE_SECONDS = 5
EXIT_UNREACHABLE = 3  # ucli's exit code when the bridge is down or drops the connection (a domain reload)
# MCP for Unity serves its editor-state snapshot from a cache refreshed on Editor ticks (seconds apart while the
# Editor is unfocused), so its `observed_at` can predate the request by a few seconds; the own bridge's is fresh and
# the live tests keep json_compare's default skew.
MCP_SKEW_MS = 10_000
MCP_PORTS = range(6400, 6500)  # MCP for Unity's bridge ports, which the captured goldens hold
REPORT_HEADER = "#"

sys.path.insert(0, str(PACKAGE_ROOT))
# Test helpers, not part of the ucli package.
from tests.live.golden_state import (  # noqa: E402
    SCRATCH, Ucli, enter_golden_scene, foreground_window, leave_golden_scene, normalise_window_layout,
    restore_window_layout, return_focus, save_window_layout,
)
from tests.live import repo_guard  # noqa: E402
from tests.live.json_compare import RunWindow, compare, load_rules  # noqa: E402
from tests.live.text_compare import compare_text, text_rules  # noqa: E402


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
    layout: str | None = None
    last: bool = False
    note: str | None = None

    @property
    def golden_stem(self) -> str:
        group, _, name = self.id.partition(".")
        stem = name or group
        return f"{group}/{stem}@{self.variant}" if self.variant else f"{group}/{stem}"

    @property
    def key(self) -> str:
        """The command id plus variant: how the rule table names it."""
        return f"{self.id}@{self.variant}" if self.variant else self.id


@dataclass
class Step:
    argv: list[str]
    projects: list[str] | None = None


@dataclass
class Capture:
    text: str
    text_exit: int
    json_text: str
    json_exit: int
    json_window: RunWindow
    text_window: RunWindow


@dataclass
class Catalog:
    commands: list[Command]
    setup: list[Step]
    skipped: dict[str, str]
    skipped_in: dict[str, dict[str, str]]
    single_pass_in: dict[str, dict[str, str]] = field(default_factory=dict)


def load_catalog(path: Path) -> Catalog:
    raw = tomllib.loads(path.read_text(encoding="utf-8"))
    commands = [Command(**entry) for entry in raw.get("command", [])]
    for command in commands:
        if command.setup not in SETUP_KINDS:
            raise ValueError(f"{command.id}: setup must be one of {SETUP_KINDS}, not {command.setup!r}")
        if command.layout not in LAYOUTS:
            raise ValueError(f"{command.id}: layout must be one of {LAYOUTS}, not {command.layout!r}")
    steps = [Step(step) if isinstance(step, list) else Step(**step) for step in raw["setup"]["steps"]]
    if raw["settings"]["scratch"] != SCRATCH:
        raise ValueError(f"[settings] scratch must be {SCRATCH} (golden_state.SCRATCH)")
    return Catalog(commands, steps, raw.get("skipped", {}), raw.get("skipped_in", {}), raw.get("single_pass_in", {}))


class CaptureRunner:
    """One project's capture: the ucli to run, its setup steps and the `{id:Name}` placeholders."""

    def __init__(self, ucli: Ucli, catalog: Catalog, project_name: str):
        self.ucli = ucli
        self.catalog = catalog
        self.project_name = project_name

    def run_pass(self, commands: list[Command], with_setup: bool) -> dict[str, Capture]:
        """Both forms, each in its own run from the golden state."""
        text = self.run_form(commands, with_setup, "text")
        json_ = self.run_form(commands, with_setup, "json")
        return {stem: Capture(text[stem][1], text[stem][0], json_[stem][1], json_[stem][0], json_[stem][2],
                              text[stem][2])
                for stem in text}

    def run_form(self, commands: list[Command], with_setup: bool, form: str) -> dict[str, tuple[int, str, RunWindow]]:
        """One run from the golden state; started again when a domain reload drops a setup step's connection (the
        step may or may not have run, so the fixtures are no longer known)."""
        for _ in range(SETUP_ATTEMPTS):
            original_scene = enter_golden_scene(self.ucli)
            try:
                if not with_setup or self.set_up(form):
                    return self.run_commands(commands, form)
                print("  a domain reload dropped a setup step; starting the run again", file=sys.stderr)
            finally:
                leave_golden_scene(self.ucli, original_scene)
                self.wait_until_settled()
        raise SystemExit(f"domain reloads dropped a setup step in {SETUP_ATTEMPTS} runs in a row")

    def set_up(self, form: str) -> bool:
        """Runs this project's `[setup]` steps, then waits for the compile they start; False when one was dropped."""
        for step in self.catalog.setup:
            if step.projects is not None and self.project_name not in step.projects:
                continue
            argv = self.resolved(step.argv, form)
            code, out = self.ucli.run(argv)
            if code == EXIT_UNREACHABLE:
                return False
            if code != 0:
                print(f"  step {' '.join(argv)} -> exit {code}: {out.strip()[:200]}", file=sys.stderr)
        self.wait_until_settled()
        return True

    def run_commands(self, commands: list[Command], form: str) -> dict[str, tuple[int, str, RunWindow]]:
        outputs: dict[str, tuple[int, str, RunWindow]] = {}
        for index, command in enumerate(commands, 1):
            print(f"  {form} [{index}/{len(commands)}] {command.key}", file=sys.stderr)
            if command.layout == "default":
                normalise_window_layout(self.ucli)
            outputs[command.golden_stem] = self.invoke(command, form)
        return outputs

    def invoke(self, command: Command, form: str) -> tuple[int, str, RunWindow]:
        for step in command.before:
            self.ucli.step(self.resolved(step, form))
        since = _now_ms()
        try:
            code, out = self.ucli.run([*FORMS[form], *self.resolved(command.argv, form)], command.timeout)
            return code, out, RunWindow(since, _now_ms(), MCP_SKEW_MS)
        finally:
            for step in command.after:
                self.ucli.step(self.resolved(step, form))

    def resolved(self, argv: list[str], form: str) -> list[str]:
        return [INSTANCE_ID.sub(lambda match: self.instance_id(match.group(1)),
                                word.replace("{form}", form).replace("{goldens}", GOLDENS_DIR.as_posix()))
                for word in argv]

    def restart_editor(self) -> None:
        """Closes and reopens the Editor (it forgets deleted asset paths), then waits until the bridge answers."""
        print("restarting the Editor", file=sys.stderr)
        developer_window = foreground_window()
        self.ucli.step(["close"])
        deadline = time.monotonic() + READY_TIMEOUT_SECONDS
        while self.ucli.run(["open"])[0] != 0:  # refused while the old Editor still holds Temp/UnityLockfile
            if time.monotonic() > deadline:
                raise SystemExit("the Editor could not be reopened")
            time.sleep(5)
        self.wait_until_settled()
        self.release_focus(developer_window)

    def release_focus(self, developer_window: int | None) -> None:
        """A reopened Editor takes the OS focus; the golden state wants it unfocused, so hand the focus back."""
        if not self.editor_is_focused():
            return
        return_focus(developer_window)
        time.sleep(FOCUS_SETTLE_SECONDS)  # MCP for Unity's state snapshot catches up on the next Editor tick
        if self.editor_is_focused():
            print("  warning: the reopened Editor kept the focus (editor.is_focused will read true)", file=sys.stderr)

    def editor_is_focused(self) -> bool:
        code, out = self.ucli.run(["--json", "editor", "state"])
        try:
            return code == 0 and json.loads(out)["editor"]["is_focused"] is True
        except (ValueError, LookupError, TypeError):
            return False

    def wait_until_settled(self) -> None:
        """Waits out the compile and domain reload a step may have started (creating or deleting the fixture script
        does), so the next step does not lose its connection to the reload: idle twice, a few seconds apart."""
        deadline = time.monotonic() + READY_TIMEOUT_SECONDS
        ready_in_a_row = 0
        while ready_in_a_row < 2:
            if time.monotonic() > deadline:
                raise SystemExit(f"the Editor was not ready within {READY_TIMEOUT_SECONDS}s")
            time.sleep(SETTLE_POLL_SECONDS)  # a reload starts a moment after the change that causes it
            code, out = self.ucli.run(["status"], timeout=60)
            is_idle = code == 0 and out.startswith("ready") and "compiling=no" in out
            ready_in_a_row = ready_in_a_row + 1 if is_idle else 0

    def instance_id(self, name: str) -> str:
        """`{id:Name}`: the instance id of the golden scene's GameObject `Name` (they differ on every run); 0 (an id
        that resolves to nothing) when the Editor cannot find it, so the command's golden records that failure."""
        code, out = self.ucli.run(["--json", "go", "find", name])
        try:
            return str(json.loads(out)[0]["instanceID"])
        except (ValueError, LookupError, TypeError):
            print(f"  {{id:{name}}}: no GameObject found (exit {code}): {out.strip()[:200]}", file=sys.stderr)
            return "0"


def run_all(runner: CaptureRunner, commands: list[Command], passes: int, restart: bool,
            single_pass: Collection[str] = ()) -> list[dict[str, Capture]]:
    """`passes` passes of the ordinary commands (with fixtures), then `passes` passes of the `last` ones. A command
    in `single_pass` (id or id@variant) runs in the first pass only."""
    results: list[dict[str, Capture]] = [{} for _ in range(passes)]
    for is_last, with_setup in ((False, True), (True, False)):
        group = [command for command in commands if command.last == is_last]
        for number in range(passes):
            chosen = [command for command in group
                      if number == 0 or not {command.id, command.key} & set(single_pass)]
            if not chosen:
                continue
            if restart:
                runner.restart_editor()
            print(f"pass {number + 1}{' (last)' if is_last else ''}: {len(chosen)} commands", file=sys.stderr)
            results[number].update(runner.run_pass(chosen, with_setup=with_setup))
    return results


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
        command = by_stem[stem]
        entry = {"id": command.id, "argv": command.argv, "exit": capture.text_exit, "json_exit": capture.json_exit}
        if command.note:
            entry["note"] = command.note
        index["commands"][stem] = entry
    index["commands"] = dict(sorted(index["commands"].items()))
    index_path.write_text(json.dumps(index, indent=1, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


def rule_check(golden: dict[str, Capture], second: dict[str, Capture], commands: list[Command],
               rule_table: dict) -> dict[str, list[str]]:
    """Pass 2 against pass 1 under the rule table, both forms: per golden stem, the differences no rule allows."""
    by_stem = {command.golden_stem: command for command in commands}
    problems: dict[str, list[str]] = {}
    for stem, capture in sorted(golden.items()):
        other = second.get(stem)
        if other is not None:
            key = by_stem[stem].key
            problems[stem] = ([f"text: {line}" for line in check_text(capture.text, other.text, key, rule_table,
                                                                         other.text_window)]
                              + check_json(capture.json_text, other.json_text, key, rule_table, other.json_window))
    return problems


def check_text(golden: str, actual: str, key: str, rule_table: dict, window: RunWindow,
               ports: range = MCP_PORTS) -> list[str]:
    """`ports` is the range the output under test may hold in a `port` leaf: MCP for Unity's (6400 up) while the goldens
    are captured from it (the default), ucli's own bridge's (6500-6599) when the output comes from our bridge."""
    return compare_text(golden, actual, text_rules(rule_table, key), window, ports=ports)


def check_json(golden: str, actual: str, key: str, rule_table: dict, window: RunWindow,
               ports: range = MCP_PORTS) -> list[str]:
    """`--json` output: a document field for field; an error line (not JSON) as text, with the text rules."""
    try:
        expected, document = json.loads(golden), json.loads(actual)
    except ValueError:
        return [f"json-form text: {line}" for line in check_text(golden, actual, key, rule_table, window, ports)]
    # No `earlier`: a sequence restarts with every domain reload, and the passes are reloads apart.
    return [f"json: {line}" for line in compare(expected, document, load_rules(rule_table, key), window,
                                                ports=ports)]


def write_rule_check(report: Path, problems: dict[str, list[str]], started: int,
                     explained: Mapping[str, str] | None = None) -> int:
    """Merges this run's lines into the report (earlier lines of stems not checked now are kept, unless the stem no
    longer has a golden); returns the total. `explained` (stem -> reason) are the project's single-pass commands: a
    comment line each, not a problem."""
    explained = explained or {}
    kept = []
    if report.exists():
        for line in report.read_text(encoding="utf-8").splitlines():
            stem = line.split(": ", 1)[0]
            is_current = stem not in problems and stem not in explained and (report.parent / f"{stem}.txt").exists()
            if line and not line.startswith(REPORT_HEADER) and is_current:
                kept.append(line)
    lines = sorted(kept + [f"{stem}: {problem}" for stem, found in problems.items() for problem in found])
    header = f"{REPORT_HEADER} pass 2 vs pass 1 under volatile.toml (last run {started}): {len(lines)} problem(s)\n"
    notes = "".join(f"{REPORT_HEADER} {stem}: not checked: {reason}\n" for stem, reason in sorted(explained.items()))
    report.write_text(header + notes + "".join(f"{line}\n" for line in lines), encoding="utf-8", newline="\n")
    return len(lines)


def single_pass_stems(catalog: Catalog, project_name: str) -> dict[str, str]:
    """The project's single-pass commands as golden stem -> reason."""
    reasons = catalog.single_pass_in.get(project_name, {})
    return {command.golden_stem: reasons.get(command.key, reasons.get(command.id))
            for command in catalog.commands if {command.id, command.key} & set(reasons)}


def uncovered(catalog: Catalog, project_name: str | None) -> list[str]:
    """Wire types that reach the Editor but have neither a catalog entry (for this project) nor a skip reason."""
    sys.path.insert(0, str(PACKAGE_ROOT))
    from ucli import registry
    from ucli.groups import load_all

    load_all()
    known = {command.id for command in selected(catalog.commands, project_name, None)} | set(catalog.skipped)
    if project_name:
        known |= set(catalog.skipped_in.get(project_name, {}))
    bridge_ids = {f"{spec.group}.{spec.name}" if spec.name else spec.group
                  for group in registry.groups() for spec in registry.specs_of(group) if spec.route == "bridge"}
    return sorted(bridge_ids - known)


def selected(commands: list[Command], project_name: str | None, groups: set[str] | None,
             ids: set[str] | None = None, skipped_here: dict[str, str] | None = None) -> list[Command]:
    chosen = []
    for command in commands:
        if project_name and command.projects is not None and project_name not in command.projects:
            continue
        if skipped_here and (command.id in skipped_here or command.key in skipped_here):
            continue
        if groups and command.id.split(".", 1)[0] not in groups:
            continue
        if ids and command.key not in ids and command.id not in ids:
            continue
        chosen.append(command)
    return chosen


def _now_ms() -> int:
    return time.time_ns() // 1_000_000


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--project", type=Path, help="Unity project root (its Editor must be open)")
    parser.add_argument("--name", help="golden folder name, e.g. atlantis or dailycooking")
    parser.add_argument("--commands", type=Path, default=DEFAULT_COMMANDS)
    parser.add_argument("--rules", type=Path, default=DEFAULT_RULES)
    parser.add_argument("--out", type=Path, default=DEFAULT_OUT)
    parser.add_argument("--ucli-path", type=Path, help="folder holding the `ucli` package to run (a Dev checkout)")
    parser.add_argument("--groups", help="comma-separated groups to capture (default: all)")
    parser.add_argument("--ids", help="comma-separated command ids (or id@variant) to capture")
    parser.add_argument("--passes", type=int, default=2, help="2 = run twice and check pass 2 under the rules")
    parser.add_argument("--coverage", action="store_true", help="list bridge commands with no entry and exit")
    parser.add_argument("--restart", action="store_true",
                        help="restart the Editor before every pass (a project whose Editor may be restarted)")
    args = parser.parse_args(argv)

    catalog = load_catalog(args.commands)
    if args.coverage:
        print("\n".join(uncovered(catalog, args.name)))
        return 0
    if args.project is None or args.name is None:
        parser.error("--project and --name are required to capture")
    groups = set(args.groups.split(",")) if args.groups else None
    ids = set(args.ids.split(",")) if args.ids else None
    commands = selected(catalog.commands, args.name, groups, ids, catalog.skipped_in.get(args.name))
    ucli = Ucli(args.project.resolve(), args.ucli_path.resolve() if args.ucli_path else None)
    runner = CaptureRunner(ucli, catalog, args.name)
    rule_table = tomllib.loads(args.rules.read_text(encoding="utf-8"))
    repo_before = repo_guard.snapshot(args.project)
    started = int(time.time())
    saved_layout = save_window_layout(ucli, Path(tempfile.gettempdir()) / f"ucli-golden-layout-{args.name}.wlt")
    try:
        passes = run_all(runner, commands, args.passes, args.restart, catalog.single_pass_in.get(args.name, {}))
    finally:
        restore_window_layout(ucli, saved_layout)
    out = args.out / args.name
    meta = {"captured_unix": started, "commands": len(commands), "groups": sorted(groups) if groups else "all",
            "ids": sorted(ids) if ids else "all", "passes": args.passes}
    write_goldens(out, passes[0], commands, meta)
    if len(passes) > 1:
        total = write_rule_check(out / "_rule_check.txt", rule_check(passes[0], passes[1], commands, rule_table),
                                 started, single_pass_stems(catalog, args.name))
        print(f"rule check: {total} problem(s), see {out / '_rule_check.txt'}", file=sys.stderr)
    status_after = git_status(args.project)
    if status_after != status_before:
        print("WARNING: the project's git status changed:\n" + status_after, file=sys.stderr)
        return 1
    print(f"captured {len(commands)} commands in {time.time() - started:.0f}s; git status unchanged", file=sys.stderr)
    return 0


if __name__ == "__main__":
    sys.exit(main())
