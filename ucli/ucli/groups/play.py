"""ui / click / wait-ui / here / shot / rec: the running game through the in-game agent.

`here` also works in Edit mode (through the bridge). Every other command here needs the game running.
"""
from __future__ import annotations

import base64
import binascii
from pathlib import Path
from typing import Any

from .. import runner
from ..context import EXIT_FAILED, EXIT_TIMEOUT, Context, Result, UcliError
from ..formatters import dig
from ..here import with_here_fields
from ..output import fmt_number, limit_lines
from ..route import resolve_route
from ..shots import write_shot
from .dsl import agent_spec, dual_spec, flag, opt, pos

DEFAULT_SETTLE_MS = 300
WAIT_REPLY_MARGIN_SECONDS = 5.0  # the agent answers met=false at the deadline; give that answer time to arrive

_TARGET = '#id from `ui`, "label", name, or /path suffix'


# ---- ui ------------------------------------------------------------------------------------------

def run_ui(ctx: Context, params: dict) -> Result:
    """The agent renders the scan; the client prints it as is. The screen is one unit, so only an explicit
    --limit caps it (no default cap, unlike other listings)."""
    data = runner.call_agent_data(ctx, "ui", params)
    lines = str(data.get("text", "")).splitlines()
    if ctx.limit is not None:
        lines = limit_lines(lines, ctx.limit)
    return Result(True, "\n".join(lines), data)


# ---- click ---------------------------------------------------------------------------------------

def run_click(ctx: Context, params: dict) -> Result:
    try:
        data = runner.call_agent_data(ctx, "click", with_here_fields(ctx, params))
    except UcliError as exc:
        raise _with_candidate_lines(exc) from exc
    return Result(True, str(data.get("here", "")), data)


def _with_candidate_lines(error: UcliError) -> UcliError:
    """An ambiguous target comes back with the candidates' `ui` lines: print them verbatim under the error."""
    if not isinstance(error.data, list):
        return error
    return UcliError(str(error), error.exit_code, [str(line) for line in error.data], error.data)


# ---- wait-ui -------------------------------------------------------------------------------------

def run_wait_ui(ctx: Context, params: dict) -> Result:
    """One round trip: the agent polls until the target shows unblocked (or is gone), bounded by --timeout."""
    wait_seconds = ctx.timeout
    request = {**params, "wait_ms": int(wait_seconds * 1000)}
    data = runner.call_agent_data(ctx, "wait_ui", request, wait=wait_seconds + WAIT_REPLY_MARGIN_SECONDS)
    is_gone_wait = bool(params.get("gone"))
    if not data.get("met"):
        state = "still visible" if is_gone_wait else "not visible"
        raise UcliError(f"timeout: '{params['target']}' {state} after {fmt_number(wait_seconds)}s", EXIT_TIMEOUT)
    elapsed = f"{int(data.get('elapsed_ms', 0)) / 1000:.1f}s"
    return Result(True, f"{'gone' if is_gone_wait else 'found'} after {elapsed}", data)


# ---- here ----------------------------------------------------------------------------------------

def run_here(ctx: Context, params: dict) -> Result:
    if resolve_route(HERE, ctx) == "agent":
        data = runner.call_agent_data(ctx, "here", with_here_fields(ctx, params))
        return Result(True, str(data.get("here", "")), data)
    state = runner.call_tool(ctx, "get_editor_state", {}).get("data") or {}
    return Result(True, edit_here_line(state), state)


def edit_here_line(state: Any) -> str:
    """The bridge's view when no agent answers: `edit scene=X compiling=no` (or `play … agent=none`)."""
    is_playing = bool(dig(state, "editor", "play_mode", "is_playing"))
    is_compiling = bool(dig(state, "compilation", "is_compiling") or dig(state, "compilation", "is_domain_reload_pending"))
    parts = ["play" if is_playing else "edit",
             f"scene={dig(state, 'editor', 'active_scene', 'name') or '?'}",
             f"compiling={'yes' if is_compiling else 'no'}"]
    if is_playing:
        parts.append("agent=none")
    return " ".join(parts)


# ---- shot ----------------------------------------------------------------------------------------

def run_shot(ctx: Context, params: dict) -> Result:
    """The agent captures and encodes; the client stores the file (the agent is stateless) and prints `path WxH bytes`."""
    data = runner.call_agent_data(ctx, "shot", params)
    try:
        image = base64.b64decode(str(data.get("base64", "")), validate=True)
    except (binascii.Error, ValueError) as exc:
        raise UcliError(f"the agent sent an unreadable image ({exc})", EXIT_FAILED) from exc
    if not image:
        raise UcliError("the agent sent an empty image", EXIT_FAILED)
    path = write_shot(image)
    width, height = data.get("width"), data.get("height")
    info = {"path": str(path), "width": width, "height": height, "bytes": len(image)}
    return Result(True, f"{path} {width}x{height} {len(image)}", info)


# ---- rec -----------------------------------------------------------------------------------------

NO_TAPS_SCRIPT = "# no taps recorded"


def run_rec_start(ctx: Context, params: dict) -> Result:
    reply = runner.call_agent(ctx, "rec_start", {})
    return Result(True, str(reply.get("message") or "recording"))


def run_rec_stop(ctx: Context, params: dict) -> Result:
    data = runner.call_agent_data(ctx, "rec_stop", {})
    script = str(data.get("script", ""))
    target = params.get("output")
    if target is None:
        return Result(True, script.rstrip("\n") or NO_TAPS_SCRIPT, data)
    try:
        Path(target).write_text(script, encoding="utf-8")
    except OSError as exc:
        raise UcliError(f"cannot write {target}: {exc.strerror or exc}", EXIT_FAILED) from exc
    return Result(True, f"saved {data.get('lines', 0)} lines to {target}", data)


# ---- specs ---------------------------------------------------------------------------------------

agent_spec("ui", None, run_ui,
           [flag("all", help="also list elements blocked at their centre (flagged `blocked by X`)"),
            flag("text", help="text elements only"),
            opt("under", help="only elements under this GameObject path")],
           help="the visible UI, topmost canvas first: #id [b]utton/[t]ext name \"label\" (x,y) [off]")
agent_spec("click", None, run_click,
           [pos("target", help=_TARGET),
            flag("force", help="click even when not interactable or blocked"),
            opt("settle", "settle_ms", type="int", default=DEFAULT_SETTLE_MS, help="ms to wait after the click (default 300)")],
           help="pointer down/up/click on a UI element, wait, then print the `here` line")
agent_spec("wait-ui", None, run_wait_ui,
           [pos("target", help=_TARGET), flag("gone", help="wait until it is no longer visible")],
           help="block until a UI element is visible and unblocked (--gone: absent); --timeout S bounds it; exit 4 on timeout")
HERE = dual_spec("here", None, run_here,
                 help="one line: scene, t, fps, timeScale, top canvases, plus the project's [here] fields; Edit mode: via the bridge")
agent_spec("shot", None, run_shot,
           [opt("max-w", "max_w", type="int", help="downscale to this width in px (default 540)"),
            opt("q", "quality", type="int", help="JPG quality 1-100 (default 70)"),
            opt("under", help="crop to this GameObject's screen rect")],
           help="screenshot of the game as a JPG in the temp folder; prints `path WxH bytes`")
agent_spec("rec", "start", run_rec_start, help="record the player's real taps as a ucli script")
agent_spec("rec", "stop", run_rec_stop, [opt("output", short="o", help="write the script to this file")],
           help="stop recording; print the script (or save it with -o FILE)")
