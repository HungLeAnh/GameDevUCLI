"""Token benchmark: ucli's default output against the raw JSON an MCP client gets for the same question.

Six scenarios, run one after another against the Editor of the project given by --project (default: the
current folder). Read-only; never run it in parallel with other ucli calls, the bridge keeps one client.

    python bench/compare.py [--project PATH] [--markdown]

Per scenario it reports the characters of the raw replies (the `result` objects the bridge or agent returns,
serialised as JSON) and of ucli's default stdout, plus wall milliseconds for each side. Both sides run
in-process after one untimed warm-up each, so ucli's interpreter start-up is left out; one subprocess
`ucli status` is timed separately.
The script asserts no thresholds. Scenario 6 needs the game in Play mode and is skipped otherwise; this
script never enters Play mode itself.
"""
from __future__ import annotations

import argparse
import contextlib
import io
import json
import subprocess
import sys
import time
from dataclasses import dataclass
from pathlib import Path
from typing import Callable

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from ucli import agent, bridge, cli  # noqa: E402
from ucli.context import Context  # noqa: E402
from ucli.project import find_project_root  # noqa: E402

Calls = Callable[[Context], list[dict]]


@dataclass(frozen=True)
class Scenario:
    name: str
    ucli_argv: list[str]
    raw: Calls
    needs_play_mode: bool = False


@dataclass
class Row:
    name: str
    raw_chars: int | None = None
    ucli_chars: int | None = None
    raw_ms: float | None = None
    ucli_ms: float | None = None
    exit_code: int | None = None
    note: str = ""


def bridge_call(ctx: Context, tool: str, params: dict) -> dict:
    return bridge.connect_bridge(ctx).request(tool, params)


def raw_status(ctx: Context) -> list[dict]:
    return [bridge_call(ctx, "get_editor_state", {})]


def raw_console_errors(ctx: Context) -> list[dict]:
    return [bridge_call(ctx, "read_console", {"action": "get", "types": ["error", "warning"], "format": "json"})]


def raw_tree_depth_2(ctx: Context) -> list[dict]:
    """What an MCP client does for two levels: the root page, then one call per root that has children."""
    replies = [bridge_call(ctx, "manage_scene", {"action": "get_hierarchy", "pageSize": 200})]
    for item in replies[0].get("data", {}).get("items", []):
        if item.get("childCount"):
            replies.append(bridge_call(ctx, "manage_scene",
                                       {"action": "get_hierarchy", "parent": item["instanceID"], "pageSize": 200}))
    return replies


def raw_find_by_component(ctx: Context) -> list[dict]:
    """A component search, then one get_gameobject per match (the same details ucli prints)."""
    found = bridge_call(ctx, "find_gameobjects", {"searchMethod": "by_component", "searchTerm": "Canvas",
                                                  "includeInactive": False, "pageSize": 50})
    replies = [found]
    for instance_id in found.get("data", {}).get("instanceIDs", []):
        replies.append(bridge_call(ctx, "get_gameobject", {"id": instance_id}))
    return replies


def raw_exec_expression(ctx: Context) -> list[dict]:
    return [bridge_call(ctx, "execute_code", {"action": "execute", "code": "return Application.unityVersion;",
                                              "safety_checks": True})]


def raw_ui(ctx: Context) -> list[dict]:
    client = agent.connect_agent(ctx)
    return [client.request("ui", {})]


SCENARIOS = [
    Scenario("status", ["status"], raw_status),
    Scenario("console errors", ["console", "errors"], raw_console_errors),
    Scenario("scene tree depth 2", ["scene", "tree", "--depth", "2"], raw_tree_depth_2),
    Scenario("go find by component", ["go", "find", "Canvas", "--by", "component"], raw_find_by_component),
    Scenario("exec expression", ["exec", "Application.unityVersion"], raw_exec_expression),
    Scenario("ui in Play mode", ["ui"], raw_ui, needs_play_mode=True),
]


def is_playing(ctx: Context) -> bool:
    state = bridge_call(ctx, "get_editor_state", {})
    return bool(((state.get("data") or {}).get("editor") or {}).get("play_mode", {}).get("is_playing"))


def measure_raw(ctx: Context, scenario: Scenario) -> tuple[int, float]:
    started = time.perf_counter()
    replies = scenario.raw(ctx)
    elapsed = (time.perf_counter() - started) * 1000
    chars = sum(len(json.dumps(reply, ensure_ascii=False)) for reply in replies)
    bridge.close_all_sessions()
    agent.close_all_sessions()
    return chars, elapsed


def measure_ucli(root: Path, argv: list[str]) -> tuple[int, float, int]:
    buffer = io.StringIO()
    started = time.perf_counter()
    with contextlib.redirect_stdout(buffer):
        code = cli.main(["--project", str(root), *argv])
    elapsed = (time.perf_counter() - started) * 1000
    return len(buffer.getvalue()), elapsed, code


def run_scenario(root: Path, ctx: Context, scenario: Scenario) -> Row:
    row = Row(scenario.name)
    if scenario.needs_play_mode:
        if not is_playing(ctx):
            row.note = "skipped: Editor not in Play mode"
            return row
        if not agent.is_live(ctx):
            row.note = "skipped: no agent answering in Play mode"
            return row
    measure_raw(ctx, scenario)  # warm-up on each side (first compile, first search), not recorded
    measure_ucli(root, scenario.ucli_argv)
    row.raw_chars, row.raw_ms = measure_raw(ctx, scenario)
    row.ucli_chars, row.ucli_ms, row.exit_code = measure_ucli(root, scenario.ucli_argv)
    return row


def subprocess_status_ms(root: Path) -> float:
    started = time.perf_counter()
    subprocess.run([sys.executable, "-m", "ucli.cli", "--project", str(root), "status"],
                   capture_output=True, cwd=str(ROOT), check=False)
    return (time.perf_counter() - started) * 1000


def saved_percent(raw: int, ucli: int) -> str:
    return f"{100 * (1 - ucli / raw):.0f}%" if raw else "-"


def render_text(rows: list[Row]) -> str:
    header = f"{'scenario':<22}{'raw chars':>11}{'ucli chars':>12}{'saved':>7}{'raw ms':>9}{'ucli ms':>9}  note"
    lines = [header, "-" * len(header)]
    for row in rows:
        if row.raw_chars is None:
            lines.append(f"{row.name:<22}{'-':>11}{'-':>12}{'-':>7}{'-':>9}{'-':>9}  {row.note}")
            continue
        lines.append(f"{row.name:<22}{row.raw_chars:>11}{row.ucli_chars:>12}"
                     f"{saved_percent(row.raw_chars, row.ucli_chars):>7}{row.raw_ms:>9.0f}{row.ucli_ms:>9.0f}"
                     f"  exit {row.exit_code}")
    lines.append("-" * len(header))
    lines.append(totals_line(rows))
    return "\n".join(lines)


def totals_line(rows: list[Row]) -> str:
    measured = [row for row in rows if row.raw_chars is not None]
    raw_chars = sum(row.raw_chars for row in measured)
    ucli_chars = sum(row.ucli_chars for row in measured)
    raw_ms = sum(row.raw_ms for row in measured)
    ucli_ms = sum(row.ucli_ms for row in measured)
    return (f"{'totals (' + str(len(measured)) + ' scenarios)':<22}{raw_chars:>11}{ucli_chars:>12}"
            f"{saved_percent(raw_chars, ucli_chars):>7}{raw_ms:>9.0f}{ucli_ms:>9.0f}")


def render_markdown(rows: list[Row]) -> str:
    lines = ["| scenario | raw chars | ucli chars | saved | raw ms | ucli ms | note |",
             "|---|---:|---:|---:|---:|---:|---|"]
    for row in rows:
        if row.raw_chars is None:
            lines.append(f"| {row.name} | - | - | - | - | - | {row.note} |")
        else:
            lines.append(f"| {row.name} | {row.raw_chars} | {row.ucli_chars} | "
                         f"{saved_percent(row.raw_chars, row.ucli_chars)} | {row.raw_ms:.0f} | {row.ucli_ms:.0f} "
                         f"| exit {row.exit_code} |")
    measured = [row for row in rows if row.raw_chars is not None]
    raw_chars = sum(row.raw_chars for row in measured)
    ucli_chars = sum(row.ucli_chars for row in measured)
    lines.append(f"| **totals ({len(measured)})** | **{raw_chars}** | **{ucli_chars}** | "
                 f"**{saved_percent(raw_chars, ucli_chars)}** | **{sum(r.raw_ms for r in measured):.0f}** | "
                 f"**{sum(r.ucli_ms for r in measured):.0f}** | |")
    return "\n".join(lines)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--project", type=Path, default=Path.cwd())
    parser.add_argument("--markdown", action="store_true", help="print a markdown table (for RESULTS.md)")
    args = parser.parse_args(argv)
    root = find_project_root(args.project)
    if root is None:
        print(f"error: {args.project} is not inside a Unity project")
        return 3
    ctx = Context(project_root=root)
    measure_ucli(root, ["status"])  # warm-up: imports and the first connection are not measured
    rows = [run_scenario(root, ctx, scenario) for scenario in SCENARIOS]
    startup_ms = subprocess_status_ms(root)
    print(render_markdown(rows) if args.markdown else render_text(rows))
    print(f"\nprocess start-up: `ucli status` as a subprocess took {startup_ms:.0f} ms wall (not in the table)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
