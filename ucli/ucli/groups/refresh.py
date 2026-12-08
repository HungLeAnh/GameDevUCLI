"""refresh: AssetDatabase refresh, optionally waiting for compile + reload and reporting compile errors."""
from __future__ import annotations

import time

from .. import bridge, formatters, runner
from ..context import EXIT_COMPILE_ERRORS, Context, Result
from ..output import format_result
from .dsl import flag, local_spec, opt

REFRESH_WIRE_TYPE = "refresh"
STATUS_WIRE_TYPE = "status"
CONSOLE_WIRE_TYPE = "console"
COMPILE_ERROR_FILTER = "error CS"
READY_POLLS_REQUIRED = 4   # consecutive idle polls (1 s at the default interval) = compile has not started or is over


def run_refresh(ctx: Context, params: dict) -> Result:
    tool_params = {k: v for k, v in params.items() if k in ("mode", "scope", "compile")}
    reply = runner.call_tool(ctx, REFRESH_WIRE_TYPE, tool_params)
    if not params.get("wait"):
        state = (reply.get("data") or {}).get("resulting_state", "idle")
        return Result(True, f"refresh requested ({state})", reply.get("data"))
    wait_until_idle(ctx)
    return compile_report(ctx)


def wait_until_idle(ctx: Context) -> None:
    """Poll `status` until compiling, domain reload and asset import have all stayed
    off for READY_POLLS_REQUIRED polls in a row. Reloads are ridden out by the bridge client."""
    deadline = time.monotonic() + ctx.timeout
    idle_polls = 0
    while idle_polls < READY_POLLS_REQUIRED:
        state = runner.call_tool(ctx, STATUS_WIRE_TYPE, {}).get("data") or {}
        idle_polls = idle_polls + 1 if _is_idle(state) else 0
        if idle_polls >= READY_POLLS_REQUIRED:
            return
        if time.monotonic() >= deadline:
            raise bridge.BridgeError("timeout", f"Unity still compiling/importing after {ctx.timeout:g}s")
        time.sleep(bridge.POLL_INTERVAL)


def _is_idle(state: dict) -> bool:
    return not (formatters.dig(state, "compilation", "is_compiling")
                or formatters.dig(state, "compilation", "is_domain_reload_pending")
                or formatters.dig(state, "assets", "is_updating"))


def compile_report(ctx: Context) -> Result:
    """The console's `error CS` entries (the bridge's `console` read) -> `compiled ok`, or the errors with exit 6."""
    reply = runner.call_tool(ctx, CONSOLE_WIRE_TYPE, {"types": ["error"], "format": "json",
                                                      "filterText": COMPILE_ERROR_FILTER})
    entries = reply.get("data") or []
    errors = formatters.unique_compile_errors(entries)
    text = format_result("compile_errors", entries, ctx)
    return Result(not errors, text, errors, EXIT_COMPILE_ERRORS if errors else 0)


local_spec("refresh", None, run_refresh,
           [flag("wait", help="wait for compile + reload, then print `compiled ok` or the errors (exit 6)"),
            opt("mode", help="if_dirty|force"), opt("scope", help="all|assets|scripts"),
            opt("compile", help="none|request")],
           help="refresh assets; --wait blocks until compiled")
