"""Parity harness for the Rust build (only used when UCLI_BIN is set; see conftest.external_binary).

A test that replaces a module-level Python function (FakeAdb for `adb.run`, a Recorder for `editors.run_unity`, a lambda
for `files.find_rg`, ...) keeps working against the binary: the harness serves the functions a test has replaced on a
local socket, and the binary calls the test's own fake for exactly those (UCLI_RS_TEST_CALLBACK + UCLI_RS_TEST_PATCHED).
So the fakes record the calls and every assertion stays as written. Module constants a test patches go over as
UCLI_RS_* environment variables.
"""
from __future__ import annotations

import base64
import json
import shutil
import socketserver
import subprocess
import threading
from pathlib import Path

import ucli.adb
import ucli.editors
import ucli.files

# The functions the binary can route to the test's fake, by the name both sides use. Resolved at call time.
HOOKABLE = {
    "adb.run": (ucli.adb, "run"),
    "adb.devices": (ucli.adb, "devices"),
    "adb.find_adb": (ucli.adb, "find_adb"),
    "files.find_rg": (ucli.files, "find_rg"),
    "files.run_rg": (ucli.files, "run_rg"),
    "editors.installed_editors": (ucli.editors, "installed_editors"),
    "editors.run_unity": (ucli.editors, "run_unity"),
    "editors.start_detached": (ucli.editors, "start_detached"),
    "shutil.which": (shutil, "which"),
}
ORIGINALS = {name: getattr(module, attr) for name, (module, attr) in HOOKABLE.items()}


def patched_names() -> list[str]:
    return [name for name, (module, attr) in HOOKABLE.items() if getattr(module, attr) is not ORIGINALS[name]]


def _plain(value):
    """A fake's return value as JSON: CompletedProcess, Path, Device and containers of them."""
    if isinstance(value, subprocess.CompletedProcess):
        def raw(data):
            data = data if isinstance(data, bytes) else (data or "").encode("utf-8")
            return base64.b64encode(data).decode("ascii")
        return {"returncode": value.returncode, "stdout": raw(value.stdout), "stderr": raw(value.stderr)}
    if isinstance(value, Path):
        return str(value)
    if isinstance(value, ucli.adb.Device):
        return [value.serial, value.state, value.details]
    if isinstance(value, dict):
        return {str(k): _plain(v) for k, v in value.items()}
    if isinstance(value, (list, tuple)):
        return [_plain(v) for v in value]
    return value


class _Handler(socketserver.StreamRequestHandler):
    def handle(self):
        request = json.loads(self.rfile.readline().decode("utf-8"))
        module, attr = HOOKABLE[request["fn"]]
        try:
            reply = {"ok": _plain(getattr(module, attr)(*request.get("args", [])))}
        except Exception as exc:  # the binary reports it the way the Python CLI would
            from ucli.context import UcliError
            ucli_error = {"exit_code": exc.exit_code, "details": list(exc.details)} if isinstance(exc, UcliError) else None
            reply = {"raise": {"type": type(exc).__name__, "message": str(exc), "ucli": ucli_error}}
        self.wfile.write((json.dumps(reply) + "\n").encode("utf-8"))


class _Server(socketserver.ThreadingTCPServer):
    daemon_threads = True
    allow_reuse_address = True


_server: _Server | None = None


def callback_address() -> str:
    global _server
    if _server is None:
        _server = _Server(("127.0.0.1", 0), _Handler)
        threading.Thread(target=_server.serve_forever, daemon=True).start()
    host, port = _server.server_address
    return f"{host}:{port}"


def environment() -> dict[str, str]:
    """The UCLI_RS_* variables for the current test: patched constants and the callback hook."""
    import ucli.agent
    import ucli.bridge
    import ucli.groups.offline
    import ucli.groups.test
    import ucli.peer
    import tempfile

    env = {
        "UCLI_RS_POLL_INTERVAL": repr(float(ucli.bridge.POLL_INTERVAL)),
        "UCLI_RS_NOT_RUNNING_GRACE": repr(float(ucli.bridge.NOT_RUNNING_GRACE)),
        "UCLI_RS_RELOAD_STALE_AFTER": repr(float(ucli.bridge.RELOAD_STALE_AFTER)),
        "UCLI_RS_REPLY_MARGIN": repr(float(ucli.bridge.REPLY_MARGIN_SECONDS)),
        "UCLI_RS_CONNECT_TIMEOUT": repr(float(ucli.peer.CONNECT_TIMEOUT)),
        "UCLI_RS_JOB_POLL_SECONDS": repr(float(ucli.groups.test.JOB_POLL_SECONDS)),
        "UCLI_RS_FOLLOW_POLL_SECONDS": repr(float(ucli.groups.offline.FOLLOW_POLL_SECONDS)),
        "UCLI_RS_CLOSE_POLL_SECONDS": repr(float(ucli.groups.offline.CLOSE_POLL_SECONDS)),
        "UCLI_RS_DEVICE_LOCAL_PORT": str(int(ucli.agent.DEVICE_LOCAL_PORT)),
        "UCLI_RS_TEST_HUB_DIR": str(ucli.editors.DEFAULT_HUB_EDITOR_DIR),
    }
    if tempfile.tempdir is not None:  # a patched tempfile.tempdir is what gettempdir() returns
        env["TMPDIR"] = tempfile.tempdir
    patched = patched_names()
    if patched:
        env["UCLI_RS_TEST_CALLBACK"] = callback_address()
        env["UCLI_RS_TEST_PATCHED"] = ",".join(patched)
    return env


def clear_inherited(env: dict[str, str]) -> None:
    for name in ("UCLI_RS_TEST_CALLBACK", "UCLI_RS_TEST_PATCHED"):
        env.pop(name, None)
