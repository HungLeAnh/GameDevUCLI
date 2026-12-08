"""Client for ucli's own Editor bridge: discovery file, token, framed JSON requests, transparent reload handling."""
from __future__ import annotations

import json
import re
import time
from dataclasses import dataclass
from typing import Callable

from . import discovery, project
from .context import EXIT_UNREACHABLE, Context, UcliError
from .peer import CONNECT_TIMEOUT, PeerClient, PeerError, unwrap

POLL_INTERVAL = 0.25
NOT_RUNNING_GRACE = 5.0  # a real reload keeps the discovery file with `reloading: true`; without one, no Editor
RELOAD_STALE_AFTER = 120.0  # a reload marked longer ago than this never ended: the bridge is not coming back
HANDSHAKE_PREFIX = "WELCOME UCLI-BRIDGE"
MAX_REQUEST_BYTES = 16 * 1024 * 1024  # the bridge refuses bigger request frames (its replies may be larger)
REPLY_MARGIN_SECONDS = 2.0  # the socket outwaits the bridge's own timeout, so the bridge's error arrives first
NOT_RUNNING_MESSAGE = "Unity Editor not running for this project"
DISABLED_MESSAGE = ("the ucli bridge is turned off in this Editor (Preferences > ucli > Editor bridge); "
                    "turn it on to use ucli here")
STALE_RELOAD_MESSAGE = ("the Editor began a domain reload {age:.0f}s ago and its ucli bridge has not come back; "
                        "if com.gamedev.ucli was removed or downgraded, reinstall it, otherwise restart the Editor")
# The bridge's answers to a request in flight when a domain reload begins: still queued (it never ran), or running.
RELOADING_REPLY = "the bridge is reloading"
RELOADED_WHILE_RUNNING_REPLY = "the bridge began a domain reload while the request was running; it may have run"
MAY_HAVE_RUN_MESSAGE = ("bridge dropped the connection after the request was sent; it may have run "
                        "- check before re-running")
RELOADED_MESSAGE = ("the Editor began a domain reload while the request was running; it may have run "
                    "- check before re-running")
RELOADING_AGAIN_MESSAGE = ("the Editor began another domain reload before the request could run; nothing ran "
                           "- run it again")
# BridgeRequest.TimedOutWhileRunningFormat: the request's timeout ran out after its handler had started on the main
# thread. (The other timeout, "... waiting for the Editor's main thread ...", never ran and stays a tool failure.)
TIMED_OUT_WHILE_RUNNING_REPLY = re.compile(
    r"timed out after \d+ ms while the request was running on the Editor's main thread; it may have run")
TIMED_OUT_WHILE_RUNNING_MESSAGE = ("the request timed out while it was running in the Editor; it may have run "
                                   "- check before re-running")

BridgeError = PeerError  # both wire peers fail the same way; the bridge's callers know it by this name


@dataclass(frozen=True)
class BridgeEndpoint:
    port: int
    token: str | None


class BridgeClient(PeerClient):
    """One lazily opened connection to the bridge. Every JSON request carries the session `token` and the
    caller's `timeout_ms`. `recover` (optional) is called after an unreachable failure; it waits for the Editor
    to come back and returns the endpoint to retry on.

    Retry policy: the request is re-sent exactly once, after waiting for the Editor, unless the bridge may already
    have run it - that is, the socket was opened for this request, the frame was fully written and the connection
    then dropped while awaiting the reply, or the bridge answered that a domain reload began while the request was
    running. Those cases wait for the Editor and fail with exit 3 instead of running a non-idempotent tool twice.
    A request the bridge answers `reloading` was still queued: it never ran, so it is sent again once the reload
    is over, and the caller never sees that reload."""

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
            reply = self._send(envelope)
        except BridgeError as failure:
            if failure.kind != "unreachable" or self._recover is None:
                raise
            return self._after_a_dropped_connection(envelope, failure)
        if _timed_out_while_running(reply):
            raise UcliError(TIMED_OUT_WHILE_RUNNING_MESSAGE, EXIT_UNREACHABLE)
        reload_answer = _reload_answer(reply)
        if reload_answer is None or self._recover is None:
            return reply
        return self._after_a_reload_answer(envelope, reload_answer)

    def _after_a_dropped_connection(self, envelope: dict, failure: BridgeError) -> dict:
        self._wait_for_the_editor()
        if _may_have_run(failure):
            raise UcliError(MAY_HAVE_RUN_MESSAGE, EXIT_UNREACHABLE) from failure
        return self._send(envelope)

    def _after_a_reload_answer(self, envelope: dict, reload_answer: str) -> dict:
        self.close()  # the bridge closes the connection after either reload answer
        self._wait_for_the_editor()
        if reload_answer == RELOADED_WHILE_RUNNING_REPLY:
            raise UcliError(RELOADED_MESSAGE, EXIT_UNREACHABLE)
        retried = self._send(envelope)
        if _reload_answer(retried) is not None:
            self.close()
            raise BridgeError("unreachable", RELOADING_AGAIN_MESSAGE)
        return retried

    def _send(self, envelope: dict) -> dict:
        return self._exchange_once(self._framed(envelope), self._reply_wait())

    def _wait_for_the_editor(self) -> None:
        endpoint = self._recover()
        self.port, self.token = endpoint.port, endpoint.token or self.token

    def _framed(self, envelope: dict) -> bytes:
        """The envelope with this client's current token (it can change when the Editor restarts) and timeout. The
        token goes first: before it is accepted the bridge reads only the first 64 KB of a frame."""
        stamped = {"token": self.token} if self.token else {}
        stamped.update({**envelope, "timeout_ms": int(self.timeout * 1000)})
        return json.dumps(stamped).encode("utf-8")

    def _reply_wait(self) -> float:
        return self.timeout + REPLY_MARGIN_SECONDS


def _may_have_run(failure: BridgeError) -> bool:
    return failure.sent and not failure.reused


def _timed_out_while_running(reply: dict) -> bool:
    result = reply.get("result")
    error = result.get("error") if isinstance(result, dict) and result.get("success") is False else None
    return isinstance(error, str) and TIMED_OUT_WHILE_RUNNING_REPLY.fullmatch(error) is not None


def _reload_answer(reply: dict) -> str | None:
    """RELOADING_REPLY or RELOADED_WHILE_RUNNING_REPLY when the bridge failed the request for a domain reload."""
    result = reply.get("result")
    if not isinstance(result, dict) or result.get("success") is not False:
        return None
    error = result.get("error")
    return error if error in (RELOADING_REPLY, RELOADED_WHILE_RUNNING_REPLY) else None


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
    instead of waiting out `timeout`. A bridge the user turned off is reported at once, and so is a reload marked
    more than RELOAD_STALE_AFTER ago (the package was removed or downgraded: the Editor lives, its bridge is gone)."""
    started = time.monotonic()
    deadline = started + timeout
    saw_reloading = False
    while True:
        found = discovery.read_discovery(hash_) if hash_ else None
        if found is None and hash_ and discovery.is_disabled(hash_):
            raise UcliError(DISABLED_MESSAGE, EXIT_UNREACHABLE)
        saw_reloading = saw_reloading or bool(found and found.reloading)
        if found and found.reloading:
            _fail_if_reload_is_stale(found)
        if found and not found.reloading and answers_ping(found.port):
            return BridgeEndpoint(found.port, found.token)
        now = time.monotonic()
        if not saw_reloading and now - started >= NOT_RUNNING_GRACE:
            raise UcliError(NOT_RUNNING_MESSAGE, EXIT_UNREACHABLE)
        if now >= deadline:
            raise BridgeError("timeout", f"Unity Editor did not become ready within {timeout:g}s")
        time.sleep(POLL_INTERVAL)


def _fail_if_reload_is_stale(found: discovery.BridgeDiscovery) -> None:
    if found.reloading_since is None:
        return
    age = time.time() - found.reloading_since
    if age > RELOAD_STALE_AFTER:
        raise UcliError(STALE_RELOAD_MESSAGE.format(age=age), EXIT_UNREACHABLE)


def answers_ping(port: int) -> bool:
    probe = BridgeClient(port, CONNECT_TIMEOUT)
    try:
        return probe.ping()
    finally:
        probe.close()


def token_accepted(port: int, token: str) -> bool:
    """Whether the bridge on `port` takes `token`: `status` is a read-only wire type, so it is the probe."""
    probe = BridgeClient(port, CONNECT_TIMEOUT, token)
    try:
        probe.request("status", {})
    except PeerError as failure:
        return not _rejects_the_token(failure)
    finally:
        probe.close()
    return True


def _rejects_the_token(failure: PeerError) -> bool:
    return "bridge token" in str(failure)


def _project_hash_of(ctx: Context) -> str | None:
    if ctx.project_root is None:
        return None
    return project.project_hash(project.data_path(ctx.project_root))
