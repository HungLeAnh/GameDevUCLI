"""Where a spec runs: on the bridge (Editor) or on the agent (the running game)."""
from __future__ import annotations

from typing import Literal

from . import agent
from .context import Context
from .registry import Spec


def resolve_route(spec: Spec, ctx: Context) -> Literal["bridge", "agent"]:
    """Agent-only specs and the device target always go to the agent. Specs that also work in Edit mode
    (reflect ops, `here`) go to the agent while it answers (the Editor is playing), else to the bridge.
    The agent's port file + ping is the play-mode probe: it costs no bridge round trip."""
    if spec.route == "agent" or ctx.target == "device":
        return "agent"
    return "agent" if agent.is_live(ctx) else "bridge"
