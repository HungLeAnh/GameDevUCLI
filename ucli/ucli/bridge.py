"""Client for the MCP for Unity bridge: framed JSON requests, discovery, and transparent reload handling."""
from __future__ import annotations

import time
from typing import Callable

from . import project
from .context import EXIT_UNREACHABLE, Context, UcliError
from .peer import CONNECT_TIMEOUT, PeerClient, PeerError

POLL_INTERVAL = 0.25
NOT_RUNNING_GRACE = 5.0  # a real reload sets `reloading: true` first; without it a dead port means no Editor
HANDSHAKE_PREFIX = "WELCOME UNITY-MCP"
FRAMING_TOKEN = "FRAMING=1"  # the bridge greets `WELCOME UNITY-MCP 1 FRAMING=1`; a bare `... 1` is the legacy line protocol

BridgeError = PeerError  # both wire peers fail the same way; the bridge's callers know it by this name


class BridgeClient(PeerClient):
    """One lazily opened connection to the bridge. `recover` (optional) is called after an unreachable
    failure; it waits for the Editor to come back and returns the port to retry on.

    Retry policy: the request is re-sent exactly once, unless the bridge may already have run it - that is,
    the socket was opened for this request, the frame was fully written and the connection then dropped
    while awaiting the reply. That case waits for the Editor and fails with exit 3 instead of running a
    non-idempotent tool twice."""

    peer_name = "bridge"
    handshake_prefix = HANDSHAKE_PREFIX
    wrong_peer_hint = f"a Unity MCP bridge speaking {FRAMING_TOKEN}"

    def __init__(self, port: int, timeout: float, recover: Callable[[], int] | None = None):
        super().__init__(port, timeout)
        self._recover = recover

    def _accepts_greeting(self, greeting: str) -> bool:
        return super()._accepts_greeting(greeting) and FRAMING_TOKEN in greeting.split()

    def _exchange(self, payload: bytes) -> dict:
        try:
            return self._exchange_once(payload)
        except BridgeError as first_failure:
            if first_failure.kind != "unreachable" or self._recover is None:
                raise
            self.port = self._recover()
            if _may_have_run(first_failure):
                raise UcliError("bridge dropped the connection after the request was sent; it may have run "
                                "- check before re-running", EXIT_UNREACHABLE) from first_failure
        return self._exchange_once(payload)


def _may_have_run(failure: BridgeError) -> bool:
    return failure.sent and not failure.reused


_sessions: dict[tuple, BridgeClient] = {}


def connect_bridge(ctx: Context) -> BridgeClient:
    """Discover the bridge (flag > status file > port file), wait out a reload, return a client
    that survives reloads and resets during requests. One client per project per process: the
    bridge drops older connections when a new one arrives, so commands in one run share it."""
    key = (str(ctx.project_root), ctx.port)
    session = _sessions.get(key)
    if session is not None:
        session.timeout = ctx.timeout
        return session
    hash_ = _project_hash_of(ctx)
    port = ctx.port or _discover_port(ctx, hash_)
    if ctx.port is None and _is_reloading(hash_):
        port = wait_until_ready(hash_, port, ctx.timeout)
    session = BridgeClient(port, ctx.timeout, lambda: wait_until_ready(hash_, port, ctx.timeout))
    _sessions[key] = session
    return session


def close_all_sessions() -> None:
    for session in _sessions.values():
        session.close()
    _sessions.clear()


def wait_until_ready(hash_: str | None, port: int | None, timeout: float) -> int:
    """Poll until the status file reports not-reloading AND a ping answers. Raises BridgeError(timeout).
    A port that never answers while the status file never said `reloading` is a closed Editor
    (stale status file): that fails after NOT_RUNNING_GRACE with exit 3 instead of waiting out `timeout`."""
    started = time.monotonic()
    deadline = started + timeout
    saw_reloading = False
    while True:
        status = project.read_status(hash_) if hash_ else None
        port = status.port if status else port
        reloading = status.reloading if status else False
        saw_reloading = saw_reloading or reloading
        if port and not reloading and answers_ping(port):
            return port
        now = time.monotonic()
        if not saw_reloading and now - started >= NOT_RUNNING_GRACE:
            raise UcliError("Unity Editor not running for this project", EXIT_UNREACHABLE)
        if now >= deadline:
            raise BridgeError("timeout", f"Unity Editor did not become ready within {timeout:g}s")
        time.sleep(POLL_INTERVAL)


def answers_ping(port: int) -> bool:
    probe = BridgeClient(port, CONNECT_TIMEOUT)
    try:
        return probe.ping()
    finally:
        probe.close()


def _project_hash_of(ctx: Context) -> str | None:
    if ctx.project_root is None:
        return None
    return project.project_hash(project.data_path(ctx.project_root))


def _discover_port(ctx: Context, hash_: str | None) -> int:
    if hash_ is None:
        raise UcliError("not inside a Unity project (use --project)", EXIT_UNREACHABLE)
    status = project.read_status(hash_)
    port = status.port if status else project.read_port_file(hash_)
    if port is None:
        raise UcliError(f"no Unity Editor bridge found for {ctx.project_root} (is the Editor open?)",
                        EXIT_UNREACHABLE)
    return port


def _is_reloading(hash_: str | None) -> bool:
    status = project.read_status(hash_) if hash_ else None
    return bool(status and status.reloading)
