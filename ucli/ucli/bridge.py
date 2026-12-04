"""Client for ucli's own Editor bridge: discovery file, token, framed JSON requests, transparent reload handling."""
from __future__ import annotations

import json
import time
from dataclasses import dataclass
from typing import Callable

from . import discovery, project
from .context import EXIT_UNREACHABLE, Context, UcliError
from .peer import CONNECT_TIMEOUT, PeerClient, PeerError, unwrap

POLL_INTERVAL = 0.25
NOT_RUNNING_GRACE = 5.0  # a real reload keeps the discovery file with `reloading: true`; without one, no Editor
HANDSHAKE_PREFIX = "WELCOME UCLI-BRIDGE"
MAX_REQUEST_BYTES = 16 * 1024 * 1024  # the bridge refuses bigger request frames (its replies may be larger)
REPLY_MARGIN_SECONDS = 2.0  # the socket outwaits the bridge's own timeout, so the bridge's error arrives first
NOT_RUNNING_MESSAGE = "Unity Editor not running for this project"
DISABLED_MESSAGE = ("the ucli bridge is turned off in this Editor (Preferences > ucli > Editor bridge); "
                    "turn it on to use ucli here")

BridgeError = PeerError  # both wire peers fail the same way; the bridge's callers know it by this name


@dataclass(frozen=True)
class BridgeEndpoint:
    port: int
    token: str | None


class BridgeClient(PeerClient):
    """One lazily opened connection to the bridge. Every JSON request carries the session `token` and the
    caller's `timeout_ms`. `recover` (optional) is called after an unreachable failure; it waits for the Editor
    to come back and returns the endpoint to retry on.

    Retry policy: the request is re-sent exactly once, unless the bridge may already have run it - that is,
    the socket was opened for this request, the frame was fully written and the connection then dropped
    while awaiting the reply. That case waits for the Editor and fails with exit 3 instead of running a
    non-idempotent tool twice."""

    peer_name = "bridge"
    handshake_prefix = HANDSHAKE_PREFIX
    wrong_peer_hint = "a ucli bridge"

    def __init__(self, port: int, timeout: float, token: str | None = None,
                 recover: Callable[[], BridgeEndpoint] | None = None):
        super().__init__(port, timeout)
        self.token = token
        self._recover = recover

    def request(self, type_: str, params: dict) -> dict:
        envelope = {"type": type_, "params": params}
        if len(json.dumps(envelope).encode("utf-8")) > MAX_REQUEST_BYTES:
            raise BridgeError("protocol", "request is over the bridge's 16 MB limit")
        return unwrap(self._exchange(envelope))

    def _exchange(self, envelope: dict) -> dict:
        try:
            return self._exchange_once(self._framed(envelope), self._reply_wait())
        except BridgeError as first_failure:
            if first_failure.kind != "unreachable" or self._recover is None:
                raise
            endpoint = self._recover()
            self.port, self.token = endpoint.port, endpoint.token or self.token
            if _may_have_run(first_failure):
                raise UcliError("bridge dropped the connection after the request was sent; it may have run "
                                "- check before re-running", EXIT_UNREACHABLE) from first_failure
        return self._exchange_once(self._framed(envelope), self._reply_wait())

    def _framed(self, envelope: dict) -> bytes:
        """The envelope with this client's current token (it can change when the Editor restarts) and timeout."""
        stamped = {**envelope, "timeout_ms": int(self.timeout * 1000)}
        if self.token:
            stamped["token"] = self.token
        return json.dumps(stamped).encode("utf-8")

    def _reply_wait(self) -> float:
        return self.timeout + REPLY_MARGIN_SECONDS


def _may_have_run(failure: BridgeError) -> bool:
    return failure.sent and not failure.reused


_sessions: dict[tuple, BridgeClient] = {}


def connect_bridge(ctx: Context) -> BridgeClient:
    """Find this project's bridge through its discovery file (`--port` overrides the port; the token still comes
    from the file), wait out a reload, return a client that survives reloads and resets during requests.
    One client per project per process: commands in one run share its connection."""
    key = (str(ctx.project_root), ctx.port)
    session = _sessions.get(key)
    if session is not None:
        session.timeout = ctx.timeout
        return session
    hash_ = _project_hash_of(ctx)
    endpoint = _discover(ctx, hash_)
    session = BridgeClient(endpoint.port, ctx.timeout, endpoint.token,
                           lambda: _with_port_override(ctx, wait_until_ready(hash_, ctx.timeout)))
    _sessions[key] = session
    return session


def close_all_sessions() -> None:
    for session in _sessions.values():
        session.close()
    _sessions.clear()


def _discover(ctx: Context, hash_: str | None) -> BridgeEndpoint:
    if hash_ is None:
        raise UcliError("not inside a Unity project (use --project)", EXIT_UNREACHABLE)
    found = discovery.read_discovery(hash_)
    if ctx.port is not None:
        return BridgeEndpoint(ctx.port, found.token if found else None)
    if found is not None and not found.reloading:
        return BridgeEndpoint(found.port, found.token)
    return wait_until_ready(hash_, ctx.timeout)


def _with_port_override(ctx: Context, endpoint: BridgeEndpoint) -> BridgeEndpoint:
    return BridgeEndpoint(ctx.port, endpoint.token) if ctx.port is not None else endpoint


def wait_until_ready(hash_: str | None, timeout: float) -> BridgeEndpoint:
    """Poll the discovery file until it names a bridge that is not reloading AND answers a ping. Raises
    BridgeError(timeout) after `timeout`. With no live discovery file, or one that never said `reloading`
    while its port stays dead, the Editor is not running: that fails after NOT_RUNNING_GRACE with exit 3
    instead of waiting out `timeout`. A bridge the user turned off is reported at once."""
    started = time.monotonic()
    deadline = started + timeout
    saw_reloading = False
    while True:
        found = discovery.read_discovery(hash_) if hash_ else None
        if found is None and hash_ and discovery.is_disabled(hash_):
            raise UcliError(DISABLED_MESSAGE, EXIT_UNREACHABLE)
        saw_reloading = saw_reloading or bool(found and found.reloading)
        if found and not found.reloading and answers_ping(found.port):
            return BridgeEndpoint(found.port, found.token)
        now = time.monotonic()
        if not saw_reloading and now - started >= NOT_RUNNING_GRACE:
            raise UcliError(NOT_RUNNING_MESSAGE, EXIT_UNREACHABLE)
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
