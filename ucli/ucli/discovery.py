"""Finds the Editor's ucli bridge: `~/.ucli/bridge-<project hash>.json` (`UCLI_HOME` moves it), written by the Editor.

`{"port", "pid", "token", "reloading", "unity_version", "project_path", "started_at"}`. A file whose Editor pid is no
longer alive is left over from a crash: it is deleted and ignored. The Editor rewrites the file when a domain reload
begins, so a reloading file's modification time tells when that reload began. While the user has the bridge turned off, the
Editor writes only `bridge-<hash>.disabled` (`{"pid"}`) so the client can say so instead of "not running".
On macOS / Linux the Editor writes the file 0600 (its folder 0700); one that others can read gets a warning on stderr.
"""
from __future__ import annotations

import json
import os
import stat
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Any

from . import state


@dataclass(frozen=True)
class BridgeDiscovery:
    port: int
    pid: int
    token: str
    reloading: bool
    unity_version: str
    project_path: str
    reloading_since: float | None = None  # epoch seconds the reload was marked; None when not reloading


def discovery_path(hash_: str) -> Path:
    return state.state_dir() / f"bridge-{hash_}.json"


def disabled_marker_path(hash_: str) -> Path:
    return state.state_dir() / f"bridge-{hash_}.disabled"


def read_discovery(hash_: str) -> BridgeDiscovery | None:
    """None when the file is missing or malformed, or names a dead Editor (that file is deleted)."""
    path = discovery_path(hash_)
    payload = _read_object(path)
    if payload is None:
        return None
    port, pid, token = payload.get("port"), payload.get("pid"), payload.get("token")
    if not (_is_int(port) and 0 < port < 65536 and _is_int(pid) and isinstance(token, str) and token):
        return None
    if not pid_alive(pid):
        _remove(path)
        return None
    _warn_if_others_can_read(path)
    reloading = bool(payload.get("reloading", False))
    return BridgeDiscovery(port=port, pid=pid, token=token, reloading=reloading,
                           unity_version=str(payload.get("unity_version") or ""),
                           project_path=str(payload.get("project_path") or ""),
                           reloading_since=_modified_at(path) if reloading else None)


def disabled_by(hash_: str) -> int | None:
    """The pid of the live Editor that has this project's bridge turned off, or None. Like `is_disabled`, a dead
    Editor's marker is deleted."""
    payload = _read_object(disabled_marker_path(hash_))
    pid = payload.get("pid") if payload else None
    return pid if _is_int(pid) and is_disabled(hash_) else None


def recorded_pid(hash_: str) -> int | None:
    """The pid a discovery file names, alive or not (`read_discovery` forgets a dead one); None without a usable file."""
    pid = (_read_object(discovery_path(hash_)) or {}).get("pid")
    return pid if _is_int(pid) else None


def is_disabled(hash_: str) -> bool:
    """True when a live Editor of this project has its bridge turned off; a dead Editor's marker is deleted."""
    path = disabled_marker_path(hash_)
    payload = _read_object(path)
    pid = payload.get("pid") if payload else None
    if not _is_int(pid):
        return False
    if pid_alive(pid):
        return True
    _remove(path)
    return False


def pid_alive(pid: int) -> bool:
    """Whether a process with this pid is running. Never `os.kill` on Windows: there it terminates the process."""
    if pid <= 0:
        return False
    return _windows_pid_alive(pid) if os.name == "nt" else _posix_pid_alive(pid)


def _windows_pid_alive(pid: int) -> bool:
    import ctypes
    from ctypes import wintypes

    process_query_limited_information = 0x1000
    error_access_denied = 5
    still_active = 259
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel32.OpenProcess.restype = wintypes.HANDLE
    kernel32.OpenProcess.argtypes = (wintypes.DWORD, wintypes.BOOL, wintypes.DWORD)
    kernel32.GetExitCodeProcess.argtypes = (wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD))
    kernel32.CloseHandle.argtypes = (wintypes.HANDLE,)
    handle = kernel32.OpenProcess(process_query_limited_information, False, pid)
    if not handle:
        return ctypes.get_last_error() == error_access_denied  # it exists, we may just not look at it
    try:
        exit_code = wintypes.DWORD()
        if not kernel32.GetExitCodeProcess(handle, ctypes.byref(exit_code)):
            return True
        return exit_code.value == still_active
    finally:
        kernel32.CloseHandle(handle)


def _posix_pid_alive(pid: int) -> bool:
    try:
        os.kill(pid, 0)  # signal 0: a probe on POSIX, nothing is sent
    except ProcessLookupError:
        return False
    except PermissionError:
        return True
    return True


_warned: set[str] = set()  # paths already warned about in this process


def _warn_if_others_can_read(path: Path) -> None:
    """POSIX only: one stderr warning per path when the token file is group- or world-readable."""
    if not _is_posix() or str(path) in _warned:
        return
    mode = _mode_of(path)
    if mode is None or not mode & (stat.S_IRGRP | stat.S_IROTH):
        return
    _warned.add(str(path))
    print(f"warning: {path} is readable by other users (mode {mode & 0o777:o}); whoever reads its token can drive "
          f"this Editor. Fix it with: chmod 600 {path}", file=sys.stderr)


def _is_posix() -> bool:
    return os.name == "posix"


def _mode_of(path: Path) -> int | None:
    try:
        return path.stat().st_mode
    except OSError:
        return None


def _read_object(path: Path) -> dict[str, Any] | None:
    try:
        payload = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError):
        return None
    return payload if isinstance(payload, dict) else None


def _modified_at(path: Path) -> float | None:
    try:
        return path.stat().st_mtime
    except OSError:
        return None  # removed since it was read


def _is_int(value: Any) -> bool:
    return isinstance(value, int) and not isinstance(value, bool)


def _remove(path: Path) -> None:
    try:
        path.unlink(missing_ok=True)
    except OSError:
        pass  # another client removed it first, or the Editor is rewriting it
