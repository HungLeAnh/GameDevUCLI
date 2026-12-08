"""Test doubles shared by every slice: FakeBridge speaks ucli's Editor bridge wire protocol (greeting, token,
discovery file), FakeAgent the in-game agent's (same framing and token rule, its own handshake and port file)."""
from __future__ import annotations

import json
import os
import secrets
import socket
import struct
import subprocess
import sys
import threading
import time
from pathlib import Path
from typing import Any, Callable

from ucli import framing

HANDSHAKE = "WELCOME UCLI-BRIDGE 1"
AGENT_HANDSHAKE = "WELCOME UCLI-AGENT 1"
BATCH_TYPE = "bridge.batch"
BATCH_LIMIT = 25  # BatchTool.MaxCommands
RESET = object()  # sentinel a responder returns to make the server drop the connection with a TCP reset
BRIDGE_TOKEN_REJECTED = "bad or missing bridge token"
BRIDGE_RELOADING = "the bridge is reloading"  # a request still queued when a domain reload began: it never ran
BRIDGE_RELOADED_WHILE_RUNNING = "the bridge began a domain reload while the request was running; it may have run"
# BridgeRequest.TimedOutWhileRunningFormat (C#) with 3000 ms; the "waiting for the main thread" timeout never ran.
BRIDGE_TIMED_OUT_WHILE_RUNNING = ("timed out after 3000 ms while the request was running on the Editor's main thread; "
                                  "it may have run")
BRIDGE_TIMED_OUT_QUEUED = "timed out after 3000 ms waiting for the Editor's main thread (is a modal dialog open?)"
AGENT_TOKEN_REJECTED = "bad or missing agent token"


def dead_pid() -> int:
    """The pid of a process that has already exited (what a crashed Editor leaves in its discovery file)."""
    finished = subprocess.Popen([sys.executable, "-c", "pass"])
    finished.wait()
    return finished.pid


class FinalReply:
    """A reply after which the server closes the connection (what the agent does to a bad token)."""

    def __init__(self, payload: dict):
        self.payload = payload


def success(data: Any = None, message: str = "ok") -> dict:
    result: dict = {"success": True, "message": message}
    if data is not None:
        result["data"] = data
    return {"status": "success", "result": result}


def tool_failure(error: str, data: Any = None) -> dict:
    """What the bridge sends when a tool ran and returned ErrorResponse."""
    result: dict = {"success": False, "error": error}
    if data is not None:
        result["data"] = data
    return {"status": "success", "result": result}


def protocol_error(error: str) -> dict:
    return {"status": "error", "error": error}


class FakeBridge:
    """Threaded TCP server with scripted responses per request `type` (the wire type). Like the real bridge it
    answers a literal `ping` to anyone, but every JSON request must carry its per-session `token`; a request
    without it gets an error and the connection is closed. With `discovery_dir` + `project_hash` it announces
    itself in `<discovery_dir>/bridge-<project hash>.json` (port, live pid, token, reloading).

    Usage:
        with FakeBridge(discovery_dir=dir, project_hash="ab72bf1e") as fake:
            fake.respond("status", {...})
    """

    token_rejected = BRIDGE_TOKEN_REJECTED

    def __init__(self, discovery_dir: Path | None = None, project_hash: str | None = None,
                 handshake: str = HANDSHAKE, kick_older_connections: bool = False):
        self.discovery_dir = discovery_dir
        self.kick_older_connections = kick_older_connections  # a bridge that closes every other client
        self.project_hash = project_hash
        self.handshake = handshake
        self.token = secrets.token_hex(16)
        self.rejected: list[dict] = []  # envelopes refused for their token
        self.requests: list[tuple[str, dict]] = []
        self.envelopes: list[dict] = []  # whole request objects, for fields outside params (timeout_ms)
        self.connection_count = 0
        self.port = 0
        self._handlers: dict[str, Callable[[dict], Any]] = {}
        self._pending_resets = 0
        self._listener: socket.socket | None = None
        self._lock = threading.Lock()
        self._stopping = False
        self._connections: list[socket.socket] = []

    # ---- scripting -------------------------------------------------
    def respond(self, type_: str, data: Any = None, message: str = "ok") -> None:
        self._handlers[type_] = lambda params: success(data, message)

    def respond_failure(self, type_: str, error: str, data: Any = None) -> None:
        self._handlers[type_] = lambda params: tool_failure(error, data)

    def respond_error(self, type_: str, error: str) -> None:
        self._handlers[type_] = lambda params: protocol_error(error)

    def respond_with(self, type_: str, fn: Callable[[dict], Any]) -> None:
        self._handlers[type_] = fn

    def respond_sequence(self, type_: str, responses: list[Any]) -> None:
        """Successive requests get successive responses; the last one repeats."""
        queue = list(responses)
        self._handlers[type_] = lambda params: queue.pop(0) if len(queue) > 1 else queue[0]

    def reset_next_requests(self, count: int = 1) -> None:
        """The next `count` requests are answered with a connection reset."""
        self._pending_resets = count

    def requests_of(self, type_: str) -> list[dict]:
        return [params for t, params in self.requests if t == type_]

    # ---- discovery and reload simulation ---------------------------
    @property
    def discovery_file(self) -> Path:
        assert self.discovery_dir is not None and self.project_hash, "needs discovery_dir + project_hash"
        return self.discovery_dir / f"bridge-{self.project_hash}.json"

    @property
    def disabled_marker(self) -> Path:
        return self.discovery_file.with_suffix(".disabled")

    def write_discovery(self, reloading: bool = False, pid: int | None = None) -> None:
        payload = {"port": self.port, "pid": os.getpid() if pid is None else pid, "token": self.token,
                   "reloading": reloading, "unity_version": "2022.3.62f3", "project_path": "D:/Game",
                   "started_at": "2026-12-04T09:00:00Z"}
        self.discovery_file.parent.mkdir(parents=True, exist_ok=True)
        self.discovery_file.write_text(json.dumps(payload), encoding="utf-8")

    def begin_reload(self, drop_connections: bool = True) -> None:
        """Editor starts a domain reload: the discovery file says reloading and the port refuses connections.
        `drop_connections=False` from inside a responder: its reply still goes out before that connection closes
        (what the real bridge does with a request in flight)."""
        self._close_listener()
        if drop_connections:
            self._drop_connections()
        self.write_discovery(reloading=True)

    def abandon_reload(self, seconds_ago: float) -> None:
        """A reload began `seconds_ago` and its bridge never came back (e.g. com.gamedev.ucli was removed or
        downgraded): the Editor is alive, the port refuses connections, the file still says reloading."""
        self.begin_reload()
        marked_at = time.time() - seconds_ago
        os.utime(self.discovery_file, (marked_at, marked_at))

    def close_editor(self) -> None:
        """The Editor stopped answering: the port refuses connections, the discovery file still says not reloading."""
        self._close_listener()
        self._drop_connections()

    def crash(self) -> None:
        """The Editor died: the port refuses connections and the discovery file names a pid that is gone."""
        self.close_editor()
        self.write_discovery(pid=dead_pid())

    def quit(self) -> None:
        """The Editor quit cleanly: no listener, no discovery file."""
        self.close_editor()
        self.discovery_file.unlink(missing_ok=True)

    def disable(self) -> None:
        """The user turned the bridge off: no listener, no discovery file, a disabled marker naming the Editor."""
        self.quit()
        self.disabled_marker.write_text(json.dumps({"pid": os.getpid()}), encoding="utf-8")

    def end_reload(self, after: float = 0.0) -> None:
        def finish() -> None:
            self._open_listener(self.port)
            self.write_discovery(reloading=False)
        if after <= 0:
            finish()
        else:
            threading.Timer(after, finish).start()

    # ---- lifecycle -------------------------------------------------
    def __enter__(self) -> "FakeBridge":
        self._open_listener(0)
        if self.discovery_dir is not None and self.project_hash:
            self.write_discovery()
        return self

    def __exit__(self, *exc) -> None:
        self._stopping = True
        self._close_listener()

    def _open_listener(self, port: int) -> None:
        listener = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        listener.bind(("127.0.0.1", port))
        listener.listen(8)
        self.port = listener.getsockname()[1]
        self._listener = listener
        threading.Thread(target=self._accept_loop, args=(listener,), daemon=True).start()

    def _drop_connections(self) -> None:
        with self._lock:
            connections, self._connections = self._connections, []
        for conn in connections:
            try:
                conn.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass

    def _close_listener(self) -> None:
        if self._listener is not None:
            self._listener.close()
            self._listener = None
        time.sleep(0.02)

    # ---- serving ---------------------------------------------------
    def _accept_loop(self, listener: socket.socket) -> None:
        while not self._stopping:
            try:
                conn, _ = listener.accept()
            except OSError:
                return
            if self.kick_older_connections:
                self._drop_connections()
            with self._lock:
                self.connection_count += 1
                self._connections.append(conn)
            threading.Thread(target=self._serve, args=(conn,), daemon=True).start()

    def _serve(self, conn: socket.socket) -> None:
        try:
            conn.sendall((self.handshake + "\n").encode())
            while True:
                payload = framing.recv_frame(conn)
                reply = self._answer(payload)
                if reply is RESET:
                    conn.setsockopt(socket.SOL_SOCKET, socket.SO_LINGER, struct.pack("ii", 1, 0))
                    return
                if isinstance(reply, FinalReply):
                    framing.send_frame(conn, json.dumps(reply.payload).encode())
                    return
                framing.send_frame(conn, json.dumps(reply).encode())
        except (framing.FramingError, OSError):
            return
        finally:
            conn.close()

    def _answer(self, payload: bytes) -> Any:
        if payload == b"ping":
            return {"status": "success", "result": {"message": "pong"}}
        request = json.loads(payload.decode("utf-8"))
        if request.get("token") != self.token:
            self.rejected.append(request)
            return FinalReply(protocol_error(self.token_rejected))
        type_, params = request["type"], request.get("params", {})
        self.envelopes.append(request)
        self.requests.append((type_, params))
        with self._lock:
            if self._pending_resets > 0:
                self._pending_resets -= 1
                return RESET
        if type_ == BATCH_TYPE and type_ not in self._handlers:
            return self._run_batch(params)
        handler = self._handlers.get(type_)
        if handler is None:
            return protocol_error(f"Unknown or unsupported command type: {type_}")
        return handler(params)

    def _run_batch(self, params: dict) -> dict:
        """Mimics BatchTool.cs: refuses more than the limit before running anything; otherwise one entry per command that
        ran, `{ok: true, result}` or `{ok: false, error}`; stop_on_error ends it at the first failure."""
        commands = params.get("commands", [])
        if len(commands) > BATCH_LIMIT:
            return tool_failure(f"Too many commands: {len(commands)} (at most {BATCH_LIMIT} in one batch).")
        results = []
        for command in commands:
            type_, command_params = command["type"], command.get("params", {})
            self.requests.append((type_, command_params))
            handler = self._handlers.get(type_)
            reply = handler(command_params) if handler else protocol_error(f"unknown tool {type_}")
            if reply.get("status") == "error":
                results.append({"ok": False, "error": reply["error"]})
            elif reply["result"].get("success", True):
                results.append({"ok": True, "result": reply["result"]})
            else:
                failed = {"ok": False, "error": reply["result"]["error"]}
                if "data" in reply["result"]:
                    failed["data"] = reply["result"]["data"]
                results.append(failed)
            if not results[-1]["ok"] and params.get("stop_on_error"):
                break
        return success({"results": results}, f"Ran {len(results)} of {len(commands)} command(s).")


class FakeAgent(FakeBridge):
    """The in-game UcliAgent of a playing Editor: scripted like FakeBridge (same token rule), announced through
    `<state_dir>/agent-<project hash>.json` (what UcliAgent writes) instead of the bridge's discovery file."""

    token_rejected = AGENT_TOKEN_REJECTED

    def __init__(self, state_dir: Path, project_hash: str):
        super().__init__(handshake=AGENT_HANDSHAKE)
        self.state_dir = state_dir
        self.agent_hash = project_hash

    @property
    def port_file(self) -> Path:
        return self.state_dir / f"agent-{self.agent_hash}.json"

    def __enter__(self) -> "FakeAgent":
        super().__enter__()
        self.state_dir.mkdir(parents=True, exist_ok=True)
        self.port_file.write_text(json.dumps({"port": self.port, "pid": 4242, "token": self.token}), encoding="utf-8")
        return self

    def __exit__(self, *exc) -> None:
        self.port_file.unlink(missing_ok=True)
        super().__exit__(*exc)
