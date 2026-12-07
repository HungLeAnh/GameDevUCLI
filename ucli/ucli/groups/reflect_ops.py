"""get / set / dump / find / invoke: UcliPath reflection. In Edit mode through the bridge's wire types of the same names;
while the game plays (Editor Play mode, or a device) through the in-game agent, which runs the same code.

UcliPath grammar: root `T:Type` (statics) | `S:Type` (first live instance) | `G:/Path` (GameObject) |
`A:Assets/x` (asset, Editor only); then `.member`, `[index]`, `:Component`, `(json,args)`.
"""
from __future__ import annotations

from functools import partial

from .. import runner
from ..context import EXIT_FAILED, Context, Result, UcliError
from ..registry import Spec
from ..route import resolve_route
from .dsl import dual_spec, opt, pos

DEFAULT_FIND_LIMIT = 50
ASSET_ROOT = "A:"

_EXPR = "UcliPath, e.g. G:/Canvas/Btn:Button.interactable or S:SomeType.field"


# ---- routing -------------------------------------------------------------------------------------

def run_reflect(spec: Spec, ctx: Context, params: dict) -> Result:
    """The agent op and the bridge wire type are both the command's own name (`get`, `set`, ...)."""
    if spec.group == "find":
        params = {**params, "limit": DEFAULT_FIND_LIMIT if ctx.limit is None else ctx.limit}
    if _runs_on_agent(spec, ctx, params["expr"]):
        reply = runner.call_agent(ctx, spec.group, params)
    else:
        reply = runner.call_tool(ctx, spec.wire_type, params)
    return runner.result_from_bridge(ctx, spec, reply)


def _runs_on_agent(spec: Spec, ctx: Context, expr: str) -> bool:
    """`A:` needs the AssetDatabase: it stays on the bridge in the Editor and is refused for a device."""
    if not expr.lstrip().startswith(ASSET_ROOT):
        return resolve_route(spec, ctx) == "agent"
    if ctx.target == "device":
        raise UcliError("A: is Editor only (assets cannot be loaded by path on a device)", EXIT_FAILED)
    return False


# ---- specs --------------------------------------------------------------------------------------

def _reflect_spec(name: str, args: list, fmt: str, help: str) -> None:
    spec = dual_spec(name, None, None, args, native=True, fmt=fmt, help=help)
    spec.handler = partial(run_reflect, spec)


_reflect_spec("get", [pos("expr", help=_EXPR)], "reflect_value", "read a value: ucli get S:Type.field")
_reflect_spec("set", [pos("expr", help=_EXPR), pos("value", help="JSON literal, (x,y,z), enum name, or G:/S:/A: reference")],
              "reflect_value", "assign a value; prints what it reads back")
_reflect_spec("dump", [pos("expr", help=_EXPR), opt("depth", type="int", help="nesting levels (default 2)")],
              "reflect_text", "list members of an object (or the statics of T:Type), one per line")
_reflect_spec("invoke", [pos("expr", help="a call: G:/Foo:Bar.Method(1,\"x\")")],
              "reflect_value", "call a method; arguments are JSON literals")
_reflect_spec("find", [pos("query", "expr", help="type name (live objects) or GameObject name fragment")],
              "reflect_find", "find live objects by type name, or GameObjects by name")
