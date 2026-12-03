"""console: the Unity console, deduplicated (read_console); `--new` tails it through a per-project cursor (ucli_console)."""
from __future__ import annotations

from functools import partial

from .. import project, runner, state
from ..context import Context, Result
from ..output import format_result
from ..registry import Spec
from .dsl import bridge_spec, flag, opt

TOOL = "ucli_console"
CLEARED_NOTICE = "(console was cleared)"

_READ_ARGS = [opt("grep", "filterText", help="case-insensitive substring (a regex with --new)"),
              opt("count", type="int", help="stop after N matching entries (oldest first)"),
              opt("type", "types", type="csv", help="error,warning,log (replaces the default types)"),
              flag("new", help="only entries added since the previous --new call")]


def cursor_key(ctx: Context) -> str:
    owner = project.project_hash(project.data_path(ctx.project_root)) if ctx.project_root else "default"
    return f"console_cursor_{owner}"


def read_new(ctx: Context, spec: Spec, params: dict) -> Result:
    """Entries logged since the last `--new` call. A console that shrank was cleared: read it from the start."""
    key = cursor_key(ctx)
    cursor = int(state.load_json(key, 0))
    request = {"action": "read", "types": params.get("types") or spec.fixed.get("types"),
               "grep": params.get("filterText"), "from": cursor}
    data = _read_entries(ctx, request)
    notice = ""
    if data["count"] < cursor:
        notice = CLEARED_NOTICE + "\n"
        data = _read_entries(ctx, {**request, "from": 0})
    state.save_json(key, data["count"])
    entries = [{"type": e["type"], "message": e["msg"], "file": e.get("file", ""), "line": e.get("line", 0)}
               for e in data["entries"]]
    text = format_result("console", entries, ctx) or "no new entries"
    return Result(True, notice + text, entries)


def _read_entries(ctx: Context, request: dict) -> dict:
    return runner.call_tool(ctx, TOOL, {k: v for k, v in request.items() if v is not None}).get("data") or {}


def run_console(spec: Spec, ctx: Context, params: dict) -> Result:
    if params.pop("new", False):
        return read_new(ctx, spec, params)
    return runner.run_bridge_spec(ctx, spec, params)


def _read_spec(name: str | None, types: list[str], help: str) -> None:
    spec = bridge_spec("console", name, "read_console", "get", list(_READ_ARGS), fmt="console",
                       fixed={"types": types, "format": "json"}, help=help)
    spec.handler = partial(run_console, spec)


_read_spec(None, ["error", "warning"], "errors and warnings, deduplicated: E|W message ×count file:line")
_read_spec("errors", ["error", "warning"], "errors and warnings, deduplicated")
_read_spec("log", ["log"], "plain log lines, deduplicated")
_read_spec("all", ["all"], "everything, deduplicated")
bridge_spec("console", "clear", "read_console", "clear", help="clear the console")
