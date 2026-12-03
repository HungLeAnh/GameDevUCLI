"""Test doubles shared by every slice: FakeBridge speaks the MCP for Unity wire protocol, FakeAgent the
in-game agent's (same framing, its own handshake and port file)."""
from __future__ import annotations

import json
import secrets
import socket
import struct
import threading
import time
from pathlib import Path
from typing import Any, Callable

from ucli import framing

HANDSHAKE = "WELCOME UNITY-MCP 1 FRAMING=1"
AGENT_HANDSHAKE = "WELCOME UCLI-AGENT 1"
RESET = object()  # sentinel a responder returns to make the server drop the connection with a TCP reset
AGENT_TOKEN_REJECTED = "bad or missing agent token"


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
    """Threaded TCP server with scripted responses per request `type`.

    Usage:
        with FakeBridge(status_dir=dir, project_hash="ab72bf1e") as fake:
            fake.respond("get_editor_state", {...})
    """

    def __init__(self, status_dir: Path | None = None, project_hash: str | None = None,
                 handshake: str = HANDSHAKE, kick_older_connections: bool = True):
        self.status_dir = status_dir
        self.kick_older_connections = kick_older_connections  # the real bridge closes every other client on connect
        self.project_hash = project_hash
        self.handshake = handshake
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

    # ---- reload simulation ----------------------------------------
    def write_status(self, reloading: bool = False, reason: str = "ready",
                     unity_version: str = "2022.3.62f3") -> None:
        assert self.status_dir is not None and self.project_hash, "status simulation needs status_dir + project_hash"
        payload = {"unity_port": self.port, "reloading": reloading, "reason": reason,
                   "unity_version": unity_version, "last_heartbeat": "2026-12-02T09:27:48Z"}
        path = self.status_dir / f"unity-mcp-status-{self.project_hash}.json"
        path.write_text(json.dumps(payload), encoding="utf-8")

    def begin_reload(self) -> None:
        """Editor starts a domain reload: status says reloading and the port refuses connections."""
        self._close_listener()
        self._drop_connections()
        self.write_status(reloading=True, reason="reloading")

    def close_editor(self) -> None:
        """The Editor was closed: the port refuses connections but the status file still says reloading=false."""
        self._close_listener()
        self._drop_connections()

    def end_reload(self, after: float = 0.0) -> None:
        def finish() -> None:
            self._open_listener(self.port)
            self.write_status(reloading=False)
        if after <= 0:
            finish()
        else:
            threading.Timer(after, finish).start()

    # ---- lifecycle -------------------------------------------------
    def __enter__(self) -> "FakeBridge":
        self._open_listener(0)
        if self.status_dir is not None and self.project_hash:
            self.write_status()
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
        type_, params = request["type"], request.get("params", {})
        self.envelopes.append(request)
        self.requests.append((type_, params))
        with self._lock:
            if self._pending_resets > 0:
                self._pending_resets -= 1
                return RESET
        if type_ == "batch_execute" and type_ not in self._handlers:
            return self._run_batch(params)
        handler = self._handlers.get(type_)
        if handler is None:
            return protocol_error(f"Unknown or unsupported command type: {type_}")
        return handler(params)

    def _run_batch(self, params: dict) -> dict:
        """Mimics BatchExecute.cs: per-command results; one failure marks the whole batch failed."""
        results, failed = [], 0
        for command in params.get("commands", []):
            tool, tool_params = command["tool"], command.get("params", {})
            self.requests.append((tool, tool_params))
            handler = self._handlers.get(tool)
            reply = handler(tool_params) if handler else protocol_error(f"Unknown command type: {tool}")
            if reply.get("status") == "error":
                results.append({"tool": tool, "callSucceeded": False, "error": reply["error"]})
                failed += 1
            else:
                succeeded = reply["result"].get("success", True)
                results.append({"tool": tool, "callSucceeded": succeeded, "result": reply["result"]})
                failed += 0 if succeeded else 1
            if failed and params.get("failFast"):
                break
        data = {"results": results, "callSuccessCount": len(results) - failed, "callFailureCount": failed}
        if failed:
            return tool_failure("One or more commands failed.", data)
        return success(data, "Batch execution completed.")


class FakeAgent(FakeBridge):
    """The in-game UcliAgent of a playing Editor: scripted like FakeBridge, announced through
    `<state_dir>/agent-<project hash>.json` (what UcliAgent writes) instead of an MCP status file.
    Like the real agent, it answers a literal `ping` to anyone but every JSON request must carry its
    per-launch `token`; a request without it gets an error and the connection is closed."""

    def __init__(self, state_dir: Path, project_hash: str):
        super().__init__(handshake=AGENT_HANDSHAKE, kick_older_connections=False)
        self.state_dir = state_dir
        self.agent_hash = project_hash
        self.token = secrets.token_hex(16)
        self.rejected: list[dict] = []  # envelopes refused for their token

    @property
    def port_file(self) -> Path:
        return self.state_dir / f"agent-{self.agent_hash}.json"

    def __enter__(self) -> "FakeAgent":
        super().__enter__()
        self.state_dir.mkdir(parents=True, exist_ok=True)
        self.port_file.write_text(json.dumps({"port": self.port, "pid": 4242, "token": self.token}), encoding="utf-8")
        return self

    def _answer(self, payload: bytes) -> Any:
        if payload != b"ping":
            envelope = json.loads(payload.decode("utf-8"))
            if envelope.get("token") != self.token:
                self.rejected.append(envelope)
                return FinalReply(protocol_error(AGENT_TOKEN_REJECTED))
        return super()._answer(payload)

    def __exit__(self, *exc) -> None:
        self.port_file.unlink(missing_ok=True)
        super().__exit__(*exc)
