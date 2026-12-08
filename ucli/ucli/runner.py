"""Executes a parsed spec: bridge tool calls, agent ops and handler specs. Shared by cli and by batch/replay-style handlers."""
from __future__ import annotations

import time

from .agent import connect_agent
from .bridge import connect_bridge
from .context import (ERROR_DETAIL_LINES, EXIT_FAILED, EXIT_TIMEOUT, EXIT_UNREACHABLE, Context, Result, UcliError,
                      usage_error)
from .output import format_result, render
from .peer import PeerError
from .registry import Spec

BATCH_WIRE_TYPE = "bridge.batch"
MAX_COMMANDS_PER_BATCH = 25  # BatchTool.MaxCommands: the bridge refuses larger batches (the manifest advertises it)
DEFAULT_POLL_SECONDS = 1.0
_EXIT_CODE_BY_KIND = {"unreachable": EXIT_UNREACHABLE, "timeout": EXIT_TIMEOUT, "tool": EXIT_FAILED,
                      "protocol": EXIT_FAILED}


def execute(ctx: Context, spec: Spec, params: dict) -> Result:
    if spec.handler is not None:
        return spec.handler(ctx, params)
    if spec.route == "bridge":
        return run_bridge_spec(ctx, spec, params)
    raise UcliError(f"route '{spec.route}' is not available for '{spec.group}' yet", EXIT_FAILED)


def is_plain_bridge_spec(spec: Spec) -> bool:
    """True when the spec is just a bridge tool call, so a run of them can be sent as one batch."""
    return spec.route == "bridge" and spec.handler is None


def bridge_command(spec: Spec, params: dict) -> tuple[str, dict]:
    """The request type and params of a bridge spec: its own wire type, or for `call` the type its first argument
    names."""
    tool_params = dict(params)
    if spec.native:
        return spec.wire_type, tool_params
    tool = tool_params.pop("tool", None)
    if not tool:
        raise usage_error("no tool given")
    return tool, tool_params


def run_bridge_spec(ctx: Context, spec: Spec, params: dict) -> Result:
    tool, tool_params = bridge_command(spec, params)
    return result_from_bridge(ctx, spec, call_tool(ctx, tool, tool_params))


def request(ctx: Context, wire_type: str, params: dict) -> dict:
    """One bridge request; returns the handler's `result` object. The one place a command module sends a wire type and
    turns a failure into a UcliError (exit 3 unreachable / "may have run", 4 timeout, 1 tool or protocol)."""
    try:
        return connect_bridge(ctx).request(wire_type, params)
    except PeerError as exc:
        raise to_ucli_error(exc) from exc


def call_tool(ctx: Context, tool: str, params: dict, follow: bool = True) -> dict:
    """One bridge request; returns the tool's `result` object. A long-running tool answers `pending` (`result.pending`
    names the job and the wire type to poll); with `follow` that job is polled here until it finishes, without it the
    pending reply is returned for the caller to follow. Failures become UcliError."""
    try:
        client = connect_bridge(ctx)
        result = client.request(tool, params)
        return _await_pending(ctx, client, tool, result) if follow else result
    except PeerError as exc:
        raise to_ucli_error(exc) from exc


def call_agent(ctx: Context, op: str, params: dict, wait: float | None = None) -> dict:
    """One agent op; returns its `result` object. `wait` = seconds the agent may take (default: --timeout).
    An agent that does not answer (stale port file, Play mode just ended) is exit 3, like a missing one."""
    client = connect_agent(ctx)
    try:
        return client.request(op, params, wait)
    except PeerError as exc:
        if exc.kind == "unreachable":
            raise UcliError(f"no ucli agent answering on 127.0.0.1:{client.port} ({exc})", EXIT_UNREACHABLE) from exc
        raise to_ucli_error(exc) from exc


def call_agent_data(ctx: Context, op: str, params: dict, wait: float | None = None) -> dict:
    """One agent op; returns the reply's `data` object (empty when the op sent none)."""
    return call_agent(ctx, op, params, wait).get("data") or {}


def call_batch(ctx: Context, commands: list[dict]) -> list[dict | None]:
    """Run `[{type, params}]` through `bridge.batch` (chunks of MAX_COMMANDS_PER_BATCH); one entry per command with its
    `result` object, or None when that command failed."""
    outcomes: list[dict | None] = []
    for start in range(0, len(commands), MAX_COMMANDS_PER_BATCH):
        chunk = commands[start:start + MAX_COMMANDS_PER_BATCH]
        report = batch_report(connect_bridge(ctx), {"commands": chunk})
        outcomes.extend(entry.get("result") if entry.get("ok") else None for entry in report.get("results", []))
    return outcomes


def batch_report(client, params: dict) -> dict:
    """Send one `bridge.batch`; returns its report: `results`, one `{ok, result}` or `{ok: false, error}` per command
    that ran. A command's failure is in its entry; a refusal of the whole batch (too many commands) is raised."""
    try:
        return client.request(BATCH_WIRE_TYPE, params).get("data") or {}
    except PeerError as exc:
        raise to_ucli_error(exc) from exc


def pending_of(result: dict) -> dict | None:
    """The `pending` object of a reply (`{job_id, poll, interval_s}`), or None when the reply is final."""
    pending = result.get("pending")
    return pending if isinstance(pending, dict) else None


def is_pending(result: dict) -> bool:
    return pending_of(result) is not None


def _await_pending(ctx: Context, client, tool: str, result: dict) -> dict:
    """Poll the wire type the pending reply names with `{"job_id"}` until a reply is no longer pending (bounded by
    ctx.timeout). A pending reply without a job id is returned as is."""
    deadline = time.monotonic() + ctx.timeout
    while (pending := pending_of(result)) is not None:
        job_id = pending.get("job_id")
        if not job_id:
            return result
        if time.monotonic() >= deadline:
            raise PeerError("timeout", f"{tool} job {job_id} still running after {ctx.timeout:g}s")
        time.sleep(float(pending.get("interval_s") or DEFAULT_POLL_SECONDS))
        result = client.request(pending.get("poll") or tool, {"job_id": job_id})
    return result


def result_from_bridge(ctx: Context, spec: Spec, result: dict) -> Result:
    """Compact render of result.data, or result.message when there is no data."""
    data = result.get("data")
    if is_pending(result):
        return Result(True, f"pending: {result.get('message') or 'job still running'}", data)
    if data in (None, "", [], {}):
        return Result(True, str(result.get("message") or "ok"), data)
    return Result(True, format_result(spec.fmt, data, ctx), data)


def to_ucli_error(exc: PeerError) -> UcliError:
    details = render(exc.data, limit=ERROR_DETAIL_LINES).splitlines() if exc.data else []
    return UcliError(str(exc), _EXIT_CODE_BY_KIND[exc.kind], details, exc.data)
