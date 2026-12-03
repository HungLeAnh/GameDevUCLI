"""adb, wrapped: discovery, device listing, selection, the agent's port forward and token, logcat.
`subprocess` is called in `run` only; tests replace `run` (a module-level callable)."""
from __future__ import annotations

import json
import os
import re
import shutil
import subprocess
from dataclasses import dataclass
from pathlib import Path

from . import editors
from .context import EXIT_FAILED, EXIT_TIMEOUT, EXIT_UNREACHABLE, EXIT_USAGE, Context, UcliError

READY_STATE = "device"
ANDROID_SDK_ENV_VARS = ("ANDROID_HOME", "ANDROID_SDK_ROOT")
EDITOR_ADB_SUBPATH = Path("Data/PlaybackEngines/AndroidPlayer/SDK/platform-tools")
ADB_TIMEOUT_SECONDS = 30.0
LOGCAT_BACKFILL_LINES = 500  # no cursor yet: the last N lines of the device's log buffer
_TIMESTAMP = re.compile(r"^\d\d-\d\d \d\d:\d\d:\d\d\.\d{3}")
_BUFFER_HEADER = "--------- beginning of"

_project_root_hint: Path | None = None  # set by resolve_serial; lets `run` find the project's Editor-bundled adb


@dataclass(frozen=True)
class Device:
    serial: str
    state: str
    details: str  # the `key:value` words `adb devices -l` adds (model, product, ...)

    @property
    def is_ready(self) -> bool:
        return self.state == READY_STATE


def adb_filename() -> str:
    return "adb.exe" if os.name == "nt" else "adb"


def find_adb(project_root: Path | None = None) -> Path:
    """PATH, then ANDROID_HOME / ANDROID_SDK_ROOT, then the Android module of the project's Unity Editor."""
    for candidate in _adb_candidates(project_root):
        if candidate is not None and Path(candidate).is_file():
            return Path(candidate)
    raise UcliError("adb not found (put it on PATH, set ANDROID_HOME, or install the Editor's Android module)",
                    EXIT_UNREACHABLE)


def _adb_candidates(project_root: Path | None):
    yield shutil.which("adb")
    for name in ANDROID_SDK_ENV_VARS:
        sdk = os.environ.get(name)
        yield Path(sdk) / "platform-tools" / adb_filename() if sdk else None
    editor = editors.project_editor(project_root) if project_root else None
    yield editor / EDITOR_ADB_SUBPATH / adb_filename() if editor else None


def run(args: list[str], serial: str | None = None,
        timeout: float = ADB_TIMEOUT_SECONDS) -> subprocess.CompletedProcess:
    """`adb [-s serial] args`, bytes output; the only place a process is started."""
    command = [str(find_adb(_project_root_hint))] + (["-s", serial] if serial else []) + args
    try:
        return subprocess.run(command, capture_output=True, timeout=timeout, check=False)
    except subprocess.TimeoutExpired:
        raise UcliError(f"adb {args[0]} timed out after {timeout:g}s", EXIT_TIMEOUT) from None
    except OSError as exc:
        raise UcliError(f"cannot run adb: {exc}", EXIT_UNREACHABLE) from exc


def run_checked(args: list[str], serial: str | None = None, timeout: float = ADB_TIMEOUT_SECONDS) -> bytes:
    """Stdout of a successful adb call; a failing call becomes an error carrying adb's own message."""
    process = run(args, serial, timeout)
    if process.returncode != 0:
        message = (decode(process.stderr).strip() or decode(process.stdout).strip()).splitlines()
        raise UcliError(f"adb {args[0]} failed: {message[0] if message else 'exit ' + str(process.returncode)}",
                        EXIT_FAILED)
    return process.stdout


def run_text(args: list[str], serial: str | None = None, timeout: float = ADB_TIMEOUT_SECONDS) -> str:
    return decode(run_checked(args, serial, timeout))


def decode(data: bytes | str | None) -> str:
    return data if isinstance(data, str) else (data or b"").decode("utf-8", errors="replace")


# ---- devices -------------------------------------------------------------------------------------

def parse_devices(output: str) -> list[Device]:
    """`adb devices -l` lines: `<serial> <state> key:value ...`; the header and daemon notices are skipped."""
    found = []
    for line in output.splitlines():
        words = line.split()
        if len(words) < 2 or line.startswith(("List of devices", "* ")):
            continue
        found.append(Device(words[0], words[1], " ".join(words[2:])))
    return found


def devices() -> list[Device]:
    return parse_devices(run_text(["devices", "-l"]))


def select_serial(requested: str | None, available: list[Device]) -> str:
    """The explicit serial, or the only ready device. Anything ambiguous or absent is an error."""
    if requested:
        return _requested_serial(requested, available)
    ready = [device for device in available if device.is_ready]
    if not ready:
        raise UcliError("no device connected (see: ucli dev devices)", EXIT_UNREACHABLE,
                        [describe(d) for d in available])
    if len(ready) > 1:
        raise UcliError("several devices connected; choose one with -d SERIAL", EXIT_USAGE,
                        [describe(d) for d in ready])
    return ready[0].serial


def _requested_serial(requested: str, available: list[Device]) -> str:
    for device in available:
        if device.serial == requested:
            if not device.is_ready:
                raise UcliError(f"device {requested} is {device.state}", EXIT_UNREACHABLE)
            return requested
    raise UcliError(f"device {requested} is not connected (see: ucli dev devices)", EXIT_UNREACHABLE,
                    [describe(d) for d in available])


def describe(device: Device) -> str:
    return " ".join(part for part in (device.serial, device.state, device.details) if part)


def use_project(project_root: Path | None) -> None:
    """Remember the project whose Editor may hold the adb to use (see `find_adb`)."""
    global _project_root_hint
    _project_root_hint = project_root


def resolve_serial(ctx: Context) -> str:
    """The device this invocation talks to (`-d [SERIAL]`)."""
    use_project(ctx.project_root)
    return select_serial(ctx.device_serial, devices())


# ---- forward -------------------------------------------------------------------------------------

def ensure_forward(serial: str, local: int, remote: int) -> None:
    """`adb forward tcp:local tcp:remote` for this serial, unless `adb forward --list` already has it."""
    wanted = [serial, f"tcp:{local}", f"tcp:{remote}"]
    if any(line.split() == wanted for line in run_text(["forward", "--list"]).splitlines()):
        return
    run_text(["forward", f"tcp:{local}", f"tcp:{remote}"], serial)


# ---- agent token ---------------------------------------------------------------------------------

AGENT_FILE_NAME = "ucli-agent.json"  # what UcliAgent writes to the app's internal files dir (Context.getFilesDir)
AGENT_LOG_TAG = "Unity"
_AGENT_LOG_LINE = re.compile(r"UCLI-AGENT token=([0-9a-f]{32}) port=\d+")
_BRIEF_LOG_LINE = re.compile(r"^[VDIWEF]/\S+\s*\(\s*(\d+)\):.*?UCLI-AGENT token=([0-9a-f]{32}) port=\d+")
_AGENT_TOKEN = re.compile(r"[0-9a-f]{32}")
_JAVA_PACKAGE = re.compile(r"[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+")


def fetch_agent_token(serial: str, package: str | None) -> str | None:
    """The running dev build's agent token: its `ucli-agent.json` in the app's internal files dir, read through
    `run-as` (Development Builds are debuggable), else the last `UCLI-AGENT` logcat line. With a package id that line
    must come from the game's own pid (any app can write the `Unity` tag). Shared storage (`Android/data`) is never
    read: other apps can read it on Android 10 and older, so the agent never writes there.
    The package id goes into a device shell command, so only a plain Java package name is used."""
    if package and _JAVA_PACKAGE.fullmatch(package):
        token = _token_in_agent_file(run(["shell", "run-as", package, "cat", f"files/{AGENT_FILE_NAME}"], serial))
        return token or _token_in_game_log(serial, package)
    return _token_in_log(run(["logcat", "-d", "-s", AGENT_LOG_TAG], serial))


def _token_in_game_log(serial: str, package: str) -> str | None:
    """The last token logged by the game's process. `-v brief` carries the pid on every API level."""
    pids = _pids_of(serial, package)
    if not pids:
        return None
    process = run(["logcat", "-d", "-v", "brief", "-s", AGENT_LOG_TAG], serial)
    if process.returncode != 0:
        return None
    tokens = [m.group(2) for m in map(_BRIEF_LOG_LINE.match, decode(process.stdout).splitlines()) if m and m.group(1) in pids]
    return tokens[-1] if tokens else None


def _pids_of(serial: str, package: str) -> set[str]:
    process = run(["shell", "pidof", package], serial)
    return set(decode(process.stdout).split()) if process.returncode == 0 else set()


def _token_in_agent_file(process: subprocess.CompletedProcess) -> str | None:
    if process.returncode != 0:
        return None
    try:
        payload = json.loads(decode(process.stdout))
    except ValueError:
        return None
    token = payload.get("token") if isinstance(payload, dict) else None
    return token if isinstance(token, str) and _AGENT_TOKEN.fullmatch(token) else None


def _token_in_log(process: subprocess.CompletedProcess) -> str | None:
    if process.returncode != 0:
        return None
    tokens = _AGENT_LOG_LINE.findall(decode(process.stdout))
    return tokens[-1] if tokens else None


# ---- logcat --------------------------------------------------------------------------------------

def logcat(serial: str, since: str | None, tags: list[str]) -> list[str]:
    """Log lines of `tags` in threadtime format: those stamped after `since`, or the last 500 without a
    cursor. adb's `-T` is inclusive, so the line stamped exactly `since` (already shown) is dropped."""
    window = ["-T", since] if since else ["-t", str(LOGCAT_BACKFILL_LINES)]
    filters = [f"{tag}:V" for tag in tags] + ["*:S"]
    output = run_text(["logcat", "-d", "-v", "threadtime", *window, *filters], serial)
    lines = [line for line in output.splitlines() if line and not line.startswith(_BUFFER_HEADER)]
    return [line for line in lines if line_timestamp(line) != since] if since else lines


def line_timestamp(line: str) -> str | None:
    match = _TIMESTAMP.match(line)
    return match.group(0) if match else None
