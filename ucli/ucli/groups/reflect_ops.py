"""get / set / dump / find / invoke: UcliPath reflection. In Edit mode through the bridge tool `ucli_reflect`;
while the game plays (Editor Play mode, or a device) through the in-game agent, which runs the same code.

UcliPath grammar: root `T:Type` (statics) | `S:Type` (first live instance) | `G:/Path` (GameObject) |
`A:Assets/x` (asset, Editor only); then `.member`, `[index]`, `:Component`, `(json,args)`.
"""
from __future__ import annotations

from .. import registry, runner
from ..context import EXIT_FAILED, Context, Result, UcliError
from ..route import resolve_route
from .dsl import dual_spec, opt, pos

TOOL = "ucli_reflect"
DEFAULT_FIND_LIMIT = 50
ASSET_ROOT = "A:"

_EXPR = "UcliPath, e.g. G:/Canvas/Btn:Button.interactable or S:SomeType.field"


# ---- routing -------------------------------------------------------------------------------------

def run_reflect(ctx: Context, params: dict) -> Result:
    spec = registry.find(params["action"], None)
    if params["action"] == "find":
        params = {**params, "limit": DEFAULT_FIND_LIMIT if ctx.limit is None else ctx.limit}
    if _runs_on_agent(spec, ctx, params["expr"]):
        op_params = {key: value for key, value in params.items() if key != "action"}
        reply = runner.call_agent(ctx, params["action"], op_params)
    else:
        reply = runner.call_tool(ctx, TOOL, params)
    return runner.result_from_bridge(ctx, spec, reply)


def _runs_on_agent(spec: registry.Spec, ctx: Context, expr: str) -> bool:
    """`A:` needs the AssetDatabase: it stays on the bridge in the Editor and is refused for a device."""
    if not expr.lstrip().startswith(ASSET_ROOT):
        return resolve_route(spec, ctx) == "agent"
    if ctx.target == "device":
        raise UcliError("A: is Editor only (assets cannot be loaded by path on a device)", EXIT_FAILED)
    return False


# ---- specs --------------------------------------------------------------------------------------

dual_spec("get", None, run_reflect, [pos("expr", help=_EXPR)], tool=TOOL, action="get", fmt="reflect_value",
          help="read a value: ucli get S:Type.field")
dual_spec("set", None, run_reflect,
          [pos("expr", help=_EXPR), pos("value", help="JSON literal, (x,y,z), enum name, or G:/S:/A: reference")],
          tool=TOOL, action="set", fmt="reflect_value", help="assign a value; prints what it reads back")
dual_spec("dump", None, run_reflect, [pos("expr", help=_EXPR), opt("depth", type="int", help="nesting levels (default 2)")],
          tool=TOOL, action="dump", fmt="reflect_text", help="list members of an object (or the statics of T:Type), one per line")
dual_spec("invoke", None, run_reflect, [pos("expr", help="a call: G:/Foo:Bar.Method(1,\"x\")")],
          tool=TOOL, action="invoke", fmt="reflect_value", help="call a method; arguments are JSON literals")
dual_spec("find", None, run_reflect, [pos("query", "expr", help="type name (live objects) or GameObject name fragment")],
          tool=TOOL, action="find", fmt="reflect_find", help="find live objects by type name, or GameObjects by name")
