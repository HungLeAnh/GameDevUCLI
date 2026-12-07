"""missing: missing scripts and broken object references in the open scene(s) or in prefab assets."""
from __future__ import annotations

from .. import runner
from ..context import Context, Result
from ..output import format_result
from .dsl import flag, native_spec, opt


def run_missing(ctx: Context, params: dict) -> Result:
    prefab_folder = params.get("prefabs")
    request = {"scope": "prefabs", "path": prefab_folder} if prefab_folder else {"scope": "scene"}
    data = runner.call_tool(ctx, "missing", request).get("data") or {}
    return Result(True, format_result("item_list", data, ctx), data)


native_spec("missing", None,
            [flag("scene", help="the loaded scene(s) (default)"),
             opt("prefabs", help="scan the prefab assets under this folder instead, e.g. Assets/Prefabs")],
            help="missing scripts and null references: /path Comp.field").handler = run_missing
