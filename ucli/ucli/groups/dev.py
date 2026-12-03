"""dev: the Android device through adb (devices, install, launch, stop, log, forward, shot, shell) and the
`UCLI_AGENT` scripting define that builds the in-game agent into a dev build.

Agent commands reach a device with the global `-d [SERIAL]` flag (see agent.connect_agent); nothing here
speaks the agent protocol."""
from __future__ import annotations

import re
import shlex
import struct

from .. import adb, project, runner, state
from ..agent import DEVICE_AGENT_PORT, DEVICE_LOCAL_PORT
from ..context import EXIT_FAILED, Context, Result, UcliError, usage_error
from ..output import limit_lines
from ..shots import write_shot
from .dsl import flag, local_spec, opt, pos

DEFAULT_LOG_LINES = 100
CRASH_TAGS = ["CRASH", "AndroidRuntime", "DEBUG", "libc"]
LOG_TAGS = ["Unity", *CRASH_TAGS]
INSTALL_TIMEOUT_SECONDS = 300.0
AGENT_DEFINE = "UCLI_AGENT"
RELEASE_BUILD_REMINDER = f"note: while {AGENT_DEFINE} is on, release builds refuse to build (Development Build only)"
PNG_SIGNATURE = b"\x89PNG\r\n\x1a\n"
PNG_HEADER_BYTES = 24  # signature + IHDR length/type + width + height
_NO_ACTIVITY = "monkey aborted"


# ---- devices / forward ---------------------------------------------------------------------------

def run_devices(ctx: Context, params: dict) -> Result:
    adb.use_project(ctx.project_root)
    found = adb.devices()
    return Result(True, "\n".join(adb.describe(d) for d in found) or "no devices",
                  [{"serial": d.serial, "state": d.state, "details": d.details} for d in found])


def run_forward(ctx: Context, params: dict) -> Result:
    serial = adb.resolve_serial(ctx)
    adb.ensure_forward(serial, DEVICE_LOCAL_PORT, DEVICE_AGENT_PORT)
    return Result(True, f"{serial}: tcp:{DEVICE_LOCAL_PORT} -> tcp:{DEVICE_AGENT_PORT}")


# ---- install / launch / stop ---------------------------------------------------------------------

def run_install(ctx: Context, params: dict) -> Result:
    serial = adb.resolve_serial(ctx)
    command = ["install", *(["-r"] if params.get("replace") else []), params["apk"]]
    adb.run_text(command, serial, max(ctx.timeout, INSTALL_TIMEOUT_SECONDS))
    return Result(True, f"installed {params['apk']} on {serial}")


def run_launch(ctx: Context, params: dict) -> Result:
    package = _package(ctx, params)
    serial = adb.resolve_serial(ctx)
    output = adb.run_text(["shell", "monkey", "-p", package, "-c", "android.intent.category.LAUNCHER", "1"], serial)
    if _NO_ACTIVITY in output:
        raise UcliError(f"{package} has no launchable activity on {serial} (is it installed?)", EXIT_FAILED)
    return Result(True, f"launched {package}")


def run_stop(ctx: Context, params: dict) -> Result:
    package = _package(ctx, params)
    adb.run_text(["shell", "am", "force-stop", package], adb.resolve_serial(ctx))
    return Result(True, f"stopped {package}")


def _package(ctx: Context, params: dict) -> str:
    package = params.get("pkg") or (project.android_package(ctx.project_root) if ctx.project_root else None)
    if not package:
        raise usage_error("no package: pass --pkg, or run inside a project whose Android applicationIdentifier is set")
    return package


# ---- log -----------------------------------------------------------------------------------------

def run_log(ctx: Context, params: dict) -> Result:
    """Filtered logcat. With --new, only lines after the previous --new call of this device."""
    serial = adb.resolve_serial(ctx)
    pattern = _compile_grep(params.get("grep"))
    cursor_key = f"logcat_cursor_{re.sub(r'[^A-Za-z0-9_.-]', '_', serial)}"
    since = state.load_json(cursor_key, None) if params.get("new") else None
    lines = adb.logcat(serial, since, CRASH_TAGS if params.get("crash") else LOG_TAGS)
    if params.get("new") and lines:
        state.save_json(cursor_key, adb.line_timestamp(lines[-1]) or since)
    shown = [line for line in lines if pattern is None or pattern.search(line)]
    shown = shown[-int(params.get("lines") or DEFAULT_LOG_LINES):]
    empty = "no new log lines" if params.get("new") else "no log lines"
    return Result(True, "\n".join(limit_lines(shown, ctx.limit if ctx.limit is not None else 0)) or empty, shown)


def _compile_grep(expression: str | None):
    try:
        return re.compile(expression) if expression else None
    except re.error as exc:
        raise usage_error(f"--grep: invalid regex ({exc})") from None


# ---- shot / shell --------------------------------------------------------------------------------

def run_shot(ctx: Context, params: dict) -> Result:
    """Full-resolution PNG straight from the device's screen; no agent, no downscale."""
    image = adb.run_checked(["exec-out", "screencap", "-p"], adb.resolve_serial(ctx))
    if not image.startswith(PNG_SIGNATURE) or len(image) < PNG_HEADER_BYTES:
        raise UcliError("adb screencap did not return a PNG (screen off or locked?)", EXIT_FAILED)
    width, height = struct.unpack(">II", image[16:PNG_HEADER_BYTES])
    path = write_shot(image, ".png")
    return Result(True, f"{path} {width}x{height} {len(image)}",
                  {"path": str(path), "width": width, "height": height, "bytes": len(image)})


def run_shell(ctx: Context, params: dict) -> Result:
    serial = adb.resolve_serial(ctx)
    output = adb.run_text(["shell", *shlex.split(params["command"])], serial).rstrip()
    return Result(True, output)


# ---- agent-define --------------------------------------------------------------------------------

def agent_define_code(enable: bool) -> str:
    """C# body: edits only UCLI_AGENT in the Android define list, keeps every other symbol and its order,
    and writes back only when the list changed (an unchanged write would still recompile)."""
    change = (f'if (!symbols.Contains("{AGENT_DEFINE}")) {{ symbols.Add("{AGENT_DEFINE}"); changed = true; }}' if enable
              else f'changed = symbols.RemoveAll(s => s == "{AGENT_DEFINE}") > 0;')
    return "\n".join([
        "var group = UnityEditor.BuildTargetGroup.Android;",
        "var symbols = new System.Collections.Generic.List<string>(UnityEditor.PlayerSettings"
        ".GetScriptingDefineSymbolsForGroup(group).Split(new[] { ';' }, System.StringSplitOptions.RemoveEmptyEntries));",
        "bool changed = false;",
        change,
        "if (changed) UnityEditor.PlayerSettings.SetScriptingDefineSymbolsForGroup(group, string.Join(\";\", symbols));",
        'return string.Join(";", symbols);',
    ])


def run_agent_define(ctx: Context, params: dict) -> Result:
    switch = params["switch"]
    if switch not in ("on", "off"):
        raise usage_error("agent-define takes on or off")
    reply = runner.call_tool(ctx, "execute_code", {"action": "execute", "code": agent_define_code(switch == "on"),
                                                   "safety_checks": True})
    data = reply.get("data") or {}
    defines = str(data.get("result") or "") if isinstance(data, dict) else ""
    lines = [f"{AGENT_DEFINE} {switch}", f"Android defines: {defines or '(none)'}"]
    if switch == "on":
        lines.append(RELEASE_BUILD_REMINDER)
    return Result(True, "\n".join(lines), {"defines": [d for d in defines.split(";") if d]})


local_spec("dev", "devices", run_devices, help="connected Android devices: serial, state, model")
local_spec("dev", "install", run_install,
           [pos("apk", help="path to the APK"), flag("replace", help="reinstall, keeping app data (-r)")],
           help="install an APK on the device")
local_spec("dev", "launch", run_launch, [opt("pkg", help="package id (default: the project's Android applicationIdentifier)")],
           help="start the app on the device")
local_spec("dev", "stop", run_stop, [opt("pkg", help="package id (default: the project's Android applicationIdentifier)")],
           help="force-stop the app")
local_spec("dev", "log", run_log,
           [flag("new", help="only lines since the previous --new call (per device)"),
            flag("crash", help="crash tags only: CRASH, AndroidRuntime, DEBUG, libc"),
            opt("grep", help="regex a line must match"),
            opt("lines", type="int", help=f"keep the last N lines (default {DEFAULT_LOG_LINES})")],
           help="logcat of tags Unity, CRASH, AndroidRuntime, DEBUG, libc")
local_spec("dev", "forward", run_forward, help=f"adb forward tcp:{DEVICE_LOCAL_PORT} tcp:{DEVICE_AGENT_PORT} (idempotent)")
local_spec("dev", "shot", run_shot, help="full-resolution PNG of the device screen via adb (works without the agent)")
local_spec("dev", "shell", run_shell, [pos("command", help='one quoted string, e.g. "pm list packages -3"')],
           help="adb shell passthrough")
local_spec("dev", "agent-define", run_agent_define, [pos("switch", help="on | off")],
           help=f"add or remove {AGENT_DEFINE} in the Android scripting defines (Editor); prints the list")
