"""Latency and golden check for ucli's own Editor bridge.

Run against the Editor of the project given by --project (default: the current folder). Read-only for the latency part;
never run it in parallel with other ucli calls.

    python bench/compare.py [--project PATH] [--runs N] [--markdown]
    python bench/compare.py --project PATH --goldens atlantis --setup-ucli-path <capture checkout>/ucli [--groups g]

Latency: per scenario, the wall milliseconds of an in-process `ucli` call (median and worst of --runs, after one untimed
warm-up), the bridge round trip of a bare `status` request, and a subprocess `ucli status` (interpreter start-up
included). Goldens (`--goldens NAME`): runs tools/compare_goldens.py, which compares every command's text and `--json`
output with the committed goldens; its exit code is this script's. No thresholds are asserted for latency.
The `ui` scenario needs the game in Play mode and is skipped otherwise; this script never enters Play mode itself.
"""
from __future__ import annotations

import argparse
import contextlib
import io
import statistics
import subprocess
import sys
import time
from dataclasses import dataclass
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from ucli import agent, bridge, cli  # noqa: E402
from ucli.context import Context  # noqa: E402
from ucli.project import find_project_root  # noqa: E402

DEFAULT_RUNS = 5
SCENARIOS = [
    ("status", ["status"], False),
    ("console errors", ["console", "errors"], False),
    ("scene tree depth 2", ["scene", "tree", "--depth", "2"], False),
    ("go find by component", ["go", "find", "Canvas", "--by", "component"], False),
    ("exec expression", ["exec", "Application.unityVersion"], False),
    ("ui in Play mode", ["ui"], True),
]


@dataclass
class Row:
    name: str
    median_ms: float | None = None
    worst_ms: float | None = None
    exit_code: int | None = None
    note: str = ""


def time_ucli(root: Path, argv: list[str]) -> tuple[float, int]:
    started = time.perf_counter()
    with contextlib.redirect_stdout(io.StringIO()):
        code = cli.main(["--project", str(root), *argv])
    return (time.perf_counter() - started) * 1000, code


def measure_scenario(root: Path, name: str, argv: list[str], runs: int) -> Row:
    time_ucli(root, argv)  # warm-up (first compile, first search), not recorded
    timings, code = [], 0
    for _ in range(runs):
        elapsed, code = time_ucli(root, argv)
        timings.append(elapsed)
    return Row(name, statistics.median(timings), max(timings), code)


def is_playing(ctx: Context) -> bool:
    data = bridge.connect_bridge(ctx).request("status", {}).get("data") or {}
    return bool((data.get("editor") or {}).get("play_mode", {}).get("is_playing"))


def run_scenario(root: Path, ctx: Context, scenario: tuple[str, list[str], bool], runs: int) -> Row:
    name, argv, needs_play_mode = scenario
    if needs_play_mode and not (is_playing(ctx) and agent.is_live(ctx)):
        return Row(name, note="skipped: Editor not in Play mode or no agent answering")
    return measure_scenario(root, name, argv, runs)


def bridge_round_trips(ctx: Context, runs: int) -> list[float]:
    client = bridge.connect_bridge(ctx)
    client.request("status", {})  # connect and warm up
    timings = []
    for _ in range(runs):
        started = time.perf_counter()
        client.request("status", {})
        timings.append((time.perf_counter() - started) * 1000)
    return timings


def subprocess_status_ms(root: Path) -> float:
    started = time.perf_counter()
    subprocess.run([sys.executable, "-m", "ucli.cli", "--project", str(root), "status"],
                   capture_output=True, cwd=str(ROOT), check=False)
    return (time.perf_counter() - started) * 1000


def render_text(rows: list[Row]) -> str:
    header = f"{'scenario':<22}{'median ms':>11}{'worst ms':>10}  note"
    lines = [header, "-" * len(header)]
    for row in rows:
        if row.median_ms is None:
            lines.append(f"{row.name:<22}{'-':>11}{'-':>10}  {row.note}")
        else:
            lines.append(f"{row.name:<22}{row.median_ms:>11.0f}{row.worst_ms:>10.0f}  exit {row.exit_code}")
    return "\n".join(lines)


def render_markdown(rows: list[Row]) -> str:
    lines = ["| scenario | median ms | worst ms | note |", "|---|---:|---:|---|"]
    for row in rows:
        if row.median_ms is None:
            lines.append(f"| {row.name} | - | - | {row.note} |")
        else:
            lines.append(f"| {row.name} | {row.median_ms:.0f} | {row.worst_ms:.0f} | exit {row.exit_code} |")
    return "\n".join(lines)


def run_latency(root: Path, runs: int, markdown: bool) -> int:
    ctx = Context(project_root=root)
    time_ucli(root, ["status"])  # warm-up: imports and the first connection are not measured
    rows = [run_scenario(root, ctx, scenario, runs) for scenario in SCENARIOS]
    round_trips = bridge_round_trips(ctx, runs)
    startup_ms = subprocess_status_ms(root)
    print(render_markdown(rows) if markdown else render_text(rows))
    print(f"\nbridge round trip (`status` request): median {statistics.median(round_trips):.0f} ms, "
          f"worst {max(round_trips):.0f} ms over {runs} requests")
    print(f"process start-up: `ucli status` as a subprocess took {startup_ms:.0f} ms wall")
    return 0


def run_goldens(args: argparse.Namespace, root: Path) -> int:
    command = [sys.executable, str(ROOT / "tools" / "compare_goldens.py"), "--project", str(root),
               "--name", args.goldens, "--setup-ucli-path", str(args.setup_ucli_path)]
    if args.groups:
        command += ["--groups", args.groups]
    return subprocess.run(command, cwd=str(ROOT), check=False).returncode


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--project", type=Path, default=Path.cwd())
    parser.add_argument("--runs", type=int, default=DEFAULT_RUNS, help="timed runs per scenario")
    parser.add_argument("--markdown", action="store_true", help="print a markdown table (for RESULTS.md)")
    parser.add_argument("--goldens", metavar="NAME", help="compare against the goldens of NAME (atlantis or dailycooking)")
    parser.add_argument("--setup-ucli-path", type=Path, help="required with --goldens: see tools/compare_goldens.py")
    parser.add_argument("--groups", help="with --goldens: comma-separated groups to compare")
    args = parser.parse_args(argv)
    if args.goldens and args.setup_ucli_path is None:
        parser.error("--goldens needs --setup-ucli-path")
    root = find_project_root(args.project)
    if root is None:
        print(f"error: {args.project} is not inside a Unity project")
        return 3
    return run_goldens(args, root) if args.goldens else run_latency(root, args.runs, args.markdown)


if __name__ == "__main__":
    sys.exit(main())
