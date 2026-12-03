"""missing: missing scripts and broken object references in the open scene(s) or in prefab assets (ucli_missing)."""
from __future__ import annotations

from .. import runner
from ..context import Context, Result
from ..output import format_result
from .dsl import flag, local_spec, opt

TOOL = "ucli_missing"


def run_missing(ctx: Context, params: dict) -> Result:
    prefab_folder = params.get("prefabs")
    request = {"action": "scan", "scope": "prefabs", "path": prefab_folder} if prefab_folder else {"action": "scan", "scope": "scene"}
    data = runner.call_tool(ctx, TOOL, request).get("data") or {}
    return Result(True, format_result("item_list", data, ctx), data)


local_spec("missing", None, run_missing,
           [flag("scene", help="the loaded scene(s) (default)"),
            opt("prefabs", help="scan the prefab assets under this folder instead, e.g. Assets/Prefabs")],
           help="missing scripts and null references: /path Comp.field")
