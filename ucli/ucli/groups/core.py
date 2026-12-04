"""Core commands: status, call, batch, help."""
from __future__ import annotations

from dataclasses import replace

from .. import registry, route, runner
from ..bridge import connect_bridge
from ..context import EXIT_FAILED, Context, Result, usage_error
from ..formatters import editor_state_line
from ..peer import PeerError
from ..registry import Arg, Spec
from ..script import BatchLine, parse_batch_lines, read_script, run_line, run_lines

CONTINUATION_INDENT = "    "


# ---- status --------------------------------------------------------------------------------

def run_status(ctx: Context, params: dict) -> Result:
    client = connect_bridge(ctx)
    try:
        state = client.request(STATUS_SPEC.wire_type, {}).get("data") or {}
    except PeerError as exc:
        raise runner.to_ucli_error(exc) from exc
    return Result(True, editor_state_line(state, client.port), state)


# ---- batch ---------------------------------------------------------------------------------

def run_batch(ctx: Context, params: dict) -> Result:
    lines = settle_dual_routes(ctx, parse_batch_lines(read_script(params.get("file"))))
    stop_on_error = bool(params.get("stop_on_error"))

    def execute_run(run_ctx: Context, run: list[BatchLine]) -> list[Result]:
        """A run of plain bridge lines goes out as one batch_execute; any other line runs on its own."""
        return _run_bridge_batch(run_ctx, run, stop_on_error) if _is_bridge_run(run) else [run_line(run_ctx, run[0])]

    return run_lines(ctx, partition_runs(lines), stop_on_error, _render_block, execute_run)


def settle_dual_routes(ctx: Context, lines: list[BatchLine]) -> list[BatchLine]:
    """A dual spec (agent while the game runs, else a bridge tool) is a plain bridge call when the game is not
    running, so consecutive Edit-mode reflect lines still share one batch_execute. One route probe per script."""
    duals = [line for line in lines if _is_dual_bridge_tool(line.spec)]
    if not duals or route.resolve_route(duals[0].spec, ctx) == "agent":
        return lines
    return [BatchLine(line.ordinal, replace(line.spec, handler=None), line.params) if _is_dual_bridge_tool(line.spec)
            else line for line in lines]


def _is_dual_bridge_tool(spec: registry.Spec) -> bool:
    return spec.route == "bridge" and spec.handler is not None and spec.tool is not None


def partition_runs(lines: list[BatchLine]) -> list[list[BatchLine]]:
    """Consecutive plain bridge lines become runs (at most 25 each); every other line stands alone."""
    runs: list[list[BatchLine]] = []
    for line in lines:
        previous = runs[-1] if runs else None
        extends_run = (previous is not None and _is_bridge_run(previous) and runner.is_plain_bridge_spec(line.spec)
                       and len(previous) < runner.MAX_COMMANDS_PER_BATCH_EXECUTE)
        if extends_run:
            previous.append(line)
        else:
            runs.append([line])
    return runs


def _is_bridge_run(run: list[BatchLine]) -> bool:
    return runner.is_plain_bridge_spec(run[0].spec)


def _run_bridge_batch(ctx: Context, run: list[BatchLine], stop_on_error: bool) -> list[Result]:
    commands = [dict(zip(("tool", "params"), runner.bridge_command(l.spec, l.params))) for l in run]
    report = runner.batch_report(connect_bridge(ctx), {"commands": commands, "failFast": stop_on_error})
    return [_command_outcome(ctx, line.spec, entry) for line, entry in zip(run, report.get("results", []))]


def _command_outcome(ctx: Context, spec: registry.Spec, entry: dict) -> Result:
    result = entry.get("result") or {}
    if entry.get("callSucceeded"):
        return runner.result_from_bridge(ctx, spec, result)
    message = entry.get("error") or result.get("error") or result.get("message") or "failed"
    return Result(False, f"error: {message}", result.get("data"), EXIT_FAILED)


def _render_block(line: BatchLine, outcome: Result) -> str:
    first, *rest = (outcome.text or "ok").splitlines() or ["ok"]
    return "\n".join([f"[{line.ordinal}] {first}"] + [CONTINUATION_INDENT + text for text in rest])


# ---- help ----------------------------------------------------------------------------------

def run_help(ctx: Context, params: dict) -> Result:
    from . import load_all, load_group

    if params.get("markdown"):
        from .meta import markdown_reference
        return Result(True, markdown_reference())
    group = params.get("group")
    if group is None:
        load_all()
        text = "\n".join(_group_line(g) for g in registry.groups())
    else:
        load_group(group)
        specs = registry.specs_of(group)
        if not specs:
            raise usage_error(f"unknown group '{group}' (see: ucli help)")
        text = "\n".join(_spec_line(spec) for spec in specs)
    return Result(True, text)


def _group_line(group: str) -> str:
    specs = registry.specs_of(group)
    bare = next((s for s in specs if s.name is None), None)
    actions = ", ".join(s.name for s in specs if s.name)
    summary = " | ".join(part for part in (bare.help if bare else "", actions) if part)
    return f"{group:<10} {summary}"


def _spec_line(spec: registry.Spec) -> str:
    usage = registry.usage_line(spec)
    return f"{usage}  - {spec.help}" if spec.help else usage


# ---- registration --------------------------------------------------------------------------

STATUS_SPEC = Spec(
    group="status", name=None, route="local", handler=run_status,
    help="Editor state in one line: ready <version> port=N play=yes|no compiling=yes|no")
registry.register(STATUS_SPEC)

registry.register(Spec(
    group="call", name=None, route="bridge", tool=None,
    args=[Arg("tool", "tool", "pos", "str", required=True, help="bridge tool name")],
    help="Call any bridge tool: call <tool> key=value ... (JSON values, dotted keys nest)"))

registry.register(Spec(
    group="batch", name=None, route="local", handler=run_batch,
    args=[Arg("file", "file", "opt", "str", short="f", help="script file (default: stdin)"),
          Arg("stop-on-error", "stop_on_error", "flag", "bool")],
    help="Run ucli lines from stdin or a file; consecutive bridge lines go in one batch_execute"))

registry.register(Spec(
    group="help", name=None, route="local", handler=run_help,
    args=[Arg("group", "group", "pos", "str"),
          Arg("markdown", "markdown", "flag", "bool", help="the full command reference as markdown")],
    help="List groups, or the actions of one group (--markdown: the full reference)"))
