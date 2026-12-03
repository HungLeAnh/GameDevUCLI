"""The project's `[here] fields` ride along on agent requests that print the `here` line."""
from __future__ import annotations

from . import projconfig
from .context import Context


def with_here_fields(ctx: Context, params: dict) -> dict:
    """The fields ride along as `extra`; the agent evaluates them (works on a device too)."""
    fields = projconfig.load(ctx.project_root).here_fields
    return {**params, "extra": fields} if fields else dict(params)
