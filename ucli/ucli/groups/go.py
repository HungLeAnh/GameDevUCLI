"""go: find and edit GameObjects (find_gameobjects, get_gameobject*, manage_gameobject)."""
from __future__ import annotations

from .. import runner
from ..context import Context, Result
from ..output import format_result
from .dsl import bridge_spec, flag, local_spec, opt, pos, search_method_opt, set_option, target_arg

SEARCH_METHODS = "name|tag|layer|component|path|id"
MAX_FIND_PAGE = 500  # find_gameobjects clamps pageSize to this


# ---- go find: ids from find_gameobjects, details from one batch of get_gameobject ----------

def run_find(ctx: Context, params: dict) -> Result:
    page_size = min(ctx.limit if ctx.limit and ctx.limit > 0 else 50, MAX_FIND_PAGE)
    search = {"searchMethod": f"by_{params.get('by') or 'name'}", "searchTerm": params["term"],
              "includeInactive": bool(params.get("inactive")), "pageSize": page_size}
    found = runner.call_tool(ctx, "find_gameobjects", search).get("data") or {}
    ids = found.get("instanceIDs") or []
    commands = [{"tool": "get_gameobject", "params": {"id": instance_id}} for instance_id in ids]
    objects = [(outcome or {}).get("data") for outcome in runner.call_batch(ctx, commands)]
    objects = [obj for obj in objects if obj]
    text = format_result("go_list", objects, ctx) if objects else "no matches"
    hidden = found.get("totalCount", len(ids)) - len(ids)
    if hidden > 0:
        text += f"\n… +{hidden} more (--limit)"
    return Result(True, text, objects)


local_spec("go", "find", run_find,
           [pos("term", help="name, tag, layer, component type, path or instance id"),
            opt("by", type="str", help=SEARCH_METHODS + " (default name)"),
            flag("inactive", help="include inactive objects")],
           help="/path [comps] active|inactive, one per match")

_TARGET = target_arg("name, path or instance id")
_BY = search_method_opt("by_name|by_path|by_id|by_tag|by_component")

bridge_spec("go", "get", "get_gameobject", args=[pos("id", type="int", help="instance id")], help="one GameObject's details")
bridge_spec("go", "components", "get_gameobject_components", args=[pos("id", type="int", help="instance id")],
            help="a GameObject's components with their properties")
bridge_spec("go", "create", "manage_gameobject", "create",
            [pos("name"), opt("parent"), opt("primitive", "primitiveType", help="Cube|Sphere|..."), opt("tag"),
             opt("layer"), opt("position", type="json", help="[x,y,z]"), opt("rotation", type="json"),
             opt("scale", type="json"), set_option("componentProperties", "Comp.field=value; repeatable")],
            help="create a GameObject")
bridge_spec("go", "modify", "manage_gameobject", "modify",
            [_TARGET, _BY, opt("name"), opt("parent"), opt("active", "setActive", type="bool"), opt("tag"), opt("layer"),
             opt("position", type="json", help="[x,y,z]"), opt("rotation", type="json"), opt("scale", type="json"),
             set_option("componentProperties", "Comp.field=value; repeatable")],
            help="rename, reparent, toggle active, move, set component fields")
bridge_spec("go", "delete", "manage_gameobject", "delete", [_TARGET, _BY], help="delete a GameObject")
bridge_spec("go", "duplicate", "manage_gameobject", "duplicate",
            [_TARGET, _BY, opt("new-name", "new_name"), opt("parent")], help="duplicate a GameObject")
