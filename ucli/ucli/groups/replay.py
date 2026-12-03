"""replay: run a script of ucli lines in this process, one `[n] ok|fail <first line>` report per line.

Needs whatever the script's lines need (the game running, the Editor up, ...)."""
from __future__ import annotations

from dataclasses import replace

from ..context import Context, Result, usage_error
from ..script import BatchLine, parse_batch_lines, read_script, run_lines, singles
from .dsl import flag, local_spec, pos


def run_replay(ctx: Context, params: dict) -> Result:
    """Parse every line first (a usage error aborts before anything runs), then dispatch them in this process."""
    lines = parse_batch_lines(read_script(params["file"]))
    if any(line.spec.group == "replay" for line in lines):
        raise usage_error("replay: a script cannot call replay")
    result = run_lines(ctx, singles(lines), bool(params.get("stop_on_error")), _render_report)
    return replace(result, data=None)


def _render_report(line: BatchLine, outcome: Result) -> str:
    return f"[{line.ordinal}] {'ok' if outcome.ok else 'fail'} {first_line(outcome.text)}".rstrip()


def first_line(text: str) -> str:
    return text.splitlines()[0] if text else ""


local_spec("replay", None, run_replay,
           [pos("file", help="script file of ucli lines"), flag("stop-on-error", "stop_on_error", help="stop at the first failing line")],
           help="run a script's lines in order; prints `[n] ok|fail <first line>`; all lines are parsed first")
