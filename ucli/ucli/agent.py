"""Client for the in-game UcliAgent. Editor target: the playing Editor announces its agent port and per-launch
token in `~/.ucli/agent-<project hash>.json`. Device target: the same client through `adb forward`; the token is
read from the device (see adb.fetch_agent_token). Every JSON request carries the token; `ping` needs none."""
from __future__ import annotations

import json
from dataclasses import dataclass

from . import adb, project, state
from .context import EXIT_UNREACHABLE, Context, UcliError
from .peer import PeerClient, PeerError, unwrap

HANDSHAKE_PREFIX = "WELCOME UCLI-AGENT"
DEVICE_AGENT_PORT = 7777  # where UcliAgent listens on the phone
DEVICE_LOCAL_PORT = 17777  # where `adb forward` exposes it here
NO_DEVICE_AGENT_MESSAGE = "no ucli agent on device (build with UCLI_AGENT define)"
NO_DEVICE_TOKEN_MESSAGE = ("no agent token on the device: `run-as <package> cat files/ucli-agent.json` failed (it needs "
                           "a Development Build of the running game) and the game logged no UCLI-AGENT line; "
                           "find the token by hand with: ucli dev log --grep UCLI-AGENT")
REPLY_MARGIN_SECONDS = 2.0  # the socket outwaits the agent's own timeout, so the agent's error arrives first
MAX_REQUEST_BYTES = 1024 * 1024  # the agent refuses bigger request frames (its replies may be larger)


@dataclass(frozen=True)
class AgentEndpoint:
    port: int
    token: str | None


class AgentClient(PeerClient):
    peer_name = "agent"
    handshake_prefix = HANDSHAKE_PREFIX
    wrong_peer_hint = "a ucli agent"

    def __init__(self, port: int, timeout: float, token: str | None = None):
        super().__init__(port, timeout)
        self.token = token

    def request(self, type_: str, params: dict, wait: float | None = None) -> dict:
        """One op. `wait` = seconds the agent may spend on it (main thread included); default: the client timeout."""
        budget = self.timeout if wait is None else wait
        # The token goes first: before it is accepted the agent reads only the first 64 KB of a frame.
        envelope = {"token": self.token} if self.token else {}
        envelope.update({"type": type_, "params": params, "timeout_ms": int(budget * 1000)})
        payload = json.dumps(envelope).encode("utf-8")
        if len(payload) > MAX_REQUEST_BYTES:
            raise PeerError("protocol", f"request of {len(payload)} bytes is over the agent's 1 MB limit")
        return unwrap(self._exchange_once(payload, budget + REPLY_MARGIN_SECONDS))


_sessions: dict[str, AgentClient] = {}


def connect_agent(ctx: Context) -> AgentClient:
    """The agent of this project's playing Editor, or of the device (`-d`); one client per target per process."""
    if ctx.target == "device":
        return _connect_device_agent(ctx)
    endpoint = agent_endpoint(ctx)
    if endpoint is None:
        raise UcliError("no ucli agent: the Editor is not in Play mode (or com.gamedev.ucli is not installed)",
                        EXIT_UNREACHABLE)
    return _session(str(ctx.project_root), endpoint, ctx.timeout)


def _connect_device_agent(ctx: Context) -> AgentClient:
    """Same AgentClient, through `adb forward`. The first call per process checks that an agent answers,
    then reads its token from the device."""
    key = f"device:{ctx.device_serial or '*'}"
    known = _sessions.get(key)
    if known is not None:
        known.timeout = ctx.timeout
        return known
    serial = adb.resolve_serial(ctx)
    adb.ensure_forward(serial, DEVICE_LOCAL_PORT, DEVICE_AGENT_PORT)
    client = _session(key, AgentEndpoint(DEVICE_LOCAL_PORT, None), ctx.timeout)
    if not client.ping():
        _drop_session(key)
        raise UcliError(NO_DEVICE_AGENT_MESSAGE, EXIT_UNREACHABLE)
    client.close()  # the probe held the agent's one slot without a token; the real request reconnects
    package = project.android_package(ctx.project_root) if ctx.project_root else None
    client.token = adb.fetch_agent_token(serial, package)
    if client.token is None:
        _drop_session(key)
        raise UcliError(NO_DEVICE_TOKEN_MESSAGE, EXIT_UNREACHABLE)
    return client


def _session(key: str, endpoint: AgentEndpoint, timeout: float) -> AgentClient:
    session = _sessions.get(key)
    if session is None or (session.port, session.token) != (endpoint.port, endpoint.token):
        if session is not None:
            session.close()
        session = _sessions[key] = AgentClient(endpoint.port, timeout, endpoint.token)
    session.timeout = timeout
    return session


def _drop_session(key: str) -> None:
    session = _sessions.pop(key, None)
    if session is not None:
        session.close()


def is_live(ctx: Context) -> bool:
    """True when this project's port file names an agent that answers a ping."""
    if agent_endpoint(ctx) is None:
        return False
    client = connect_agent(ctx)
    reachable = client.ping()
    client.close()  # the probe is unauthenticated; the next request reconnects rather than idle on the agent's one slot
    return reachable


def agent_port(ctx: Context) -> int | None:
    endpoint = agent_endpoint(ctx)
    return endpoint.port if endpoint else None


def agent_endpoint(ctx: Context) -> AgentEndpoint | None:
    """Port and token from this project's agent port file; None when it is missing or malformed."""
    if ctx.project_root is None:
        return None
    path = state.state_dir() / f"agent-{project.project_hash(project.data_path(ctx.project_root))}.json"
    try:
        payload = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return None
    if not isinstance(payload, dict):
        return None
    port, token = payload.get("port"), payload.get("token")
    if not isinstance(port, int) or isinstance(port, bool) or not 0 < port < 65536:
        return None
    return AgentEndpoint(port, token if isinstance(token, str) and token else None)


def close_all_sessions() -> None:
    for session in _sessions.values():
        session.close()
    _sessions.clear()
