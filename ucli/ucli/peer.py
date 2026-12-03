"""A framed JSON peer on 127.0.0.1: the shape both wire peers share (MCP for Unity's bridge and ucli's in-game
agent). Greeting line on connect, then `{"type", "params"}` requests answered with `{"status", "result"}`."""
from __future__ import annotations

import json
import socket
from typing import Any, Literal

from . import framing

CONNECT_TIMEOUT = 2.0

ErrorKind = Literal["unreachable", "tool", "timeout", "protocol"]


class PeerError(Exception):
    """A peer call failed. `kind` says why; `data` carries the tool's payload for kind == "tool".
    `sent` = the request frame was fully written; `reused` = it went over a socket opened by an earlier call.
    Together they say whether the peer may have acted on the request (the caller owns the retry policy)."""

    def __init__(self, kind: ErrorKind, message: str, data: Any = None, *, sent: bool = False,
                 reused: bool = False):
        super().__init__(message)
        self.kind = kind
        self.data = data
        self.sent = sent
        self.reused = reused


class PeerClient:
    """One lazily opened connection to a peer whose greeting starts with `handshake_prefix`."""

    peer_name = "peer"
    handshake_prefix = ""
    wrong_peer_hint = "a ucli peer"

    def __init__(self, port: int, timeout: float):
        self.port = port
        self.timeout = timeout
        self._socket: socket.socket | None = None

    def request(self, type_: str, params: dict) -> dict:
        """Send one request; returns the peer's `result` object (success, message, data)."""
        return unwrap(self._exchange(self._payload(type_, params)))

    def ping(self) -> bool:
        try:
            reply = self._exchange_once(b"ping")
        except PeerError:
            return False
        return reply.get("status") == "success" and (reply.get("result") or {}).get("message") == "pong"

    def close(self) -> None:
        if self._socket is not None:
            self._socket.close()
            self._socket = None

    def _payload(self, type_: str, params: dict) -> bytes:
        return json.dumps({"type": type_, "params": params}).encode("utf-8")

    def _exchange(self, payload: bytes) -> dict:
        # override hook: a subclass wraps the plain one-shot exchange (the bridge adds its retry policy)
        return self._exchange_once(payload)

    def _exchange_once(self, payload: bytes, timeout: float | None = None) -> dict:
        reused = self._socket is not None
        sock = self._connected_socket()
        sent = False
        try:
            sock.settimeout(self.timeout if timeout is None else timeout)
            framing.send_frame(sock, payload)
            sent = True
            raw = framing.recv_frame(sock)
        except TimeoutError as exc:
            self.close()
            raise PeerError("timeout", f"no reply from the {self.peer_name} within {sock.gettimeout():g}s",
                            sent=sent, reused=reused) from exc
        except framing.ConnectionClosedError as exc:
            self.close()
            raise PeerError("unreachable", f"{self.peer_name} dropped the connection ({exc})",
                            sent=sent, reused=reused) from exc
        except framing.FramingError as exc:
            self.close()
            raise PeerError("protocol", f"bad frame from the {self.peer_name}: {exc}",
                            sent=sent, reused=reused) from exc
        except OSError as exc:
            self.close()
            raise PeerError("unreachable", f"{self.peer_name} connection failed: {exc}",
                            sent=sent, reused=reused) from exc
        return parse_reply(raw, self.peer_name)

    def _accepts_greeting(self, greeting: str) -> bool:
        return greeting.startswith(self.handshake_prefix)

    def _connected_socket(self) -> socket.socket:
        if self._socket is not None:
            return self._socket
        try:
            sock = socket.create_connection(("127.0.0.1", self.port), CONNECT_TIMEOUT)
        except TimeoutError as exc:
            raise PeerError("unreachable", f"timed out connecting to 127.0.0.1:{self.port}") from exc
        except OSError as exc:
            raise PeerError("unreachable", f"cannot connect to 127.0.0.1:{self.port}: {exc}") from exc
        try:
            sock.settimeout(CONNECT_TIMEOUT)
            greeting = framing.read_handshake(sock)
        except (OSError, framing.FramingError) as exc:
            sock.close()
            raise PeerError("unreachable", f"no handshake from 127.0.0.1:{self.port}: {exc}") from exc
        if not self._accepts_greeting(greeting):
            sock.close()
            raise PeerError("protocol", f"port {self.port} is not {self.wrong_peer_hint} (greeting: {greeting[:40]!r})")
        self._socket = sock
        return sock


def parse_reply(raw: bytes, peer_name: str) -> dict:
    try:
        reply = json.loads(raw.decode("utf-8"))
    except ValueError as exc:
        raise PeerError("protocol", f"{peer_name} sent invalid JSON: {exc}") from exc
    if not isinstance(reply, dict):
        raise PeerError("protocol", f"{peer_name} reply is not a JSON object")
    return reply


def unwrap(reply: dict) -> dict:
    if reply.get("status") == "error":
        raise PeerError("tool", str(reply.get("error") or "the peer reported an error"))
    result = reply.get("result")
    if not isinstance(result, dict):
        raise PeerError("protocol", "reply has no result object")
    if result.get("success") is False:
        message = result.get("error") or result.get("message") or "tool failed"
        raise PeerError("tool", str(message), result.get("data"))
    return result
