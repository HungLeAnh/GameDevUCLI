"""go: find and edit GameObjects (served by ucli's own bridge)."""
from __future__ import annotations

from .. import runner
from ..context import Context, Result
from ..output import format_result
from ..scenebulk import run_match
from .dsl import flag, local_spec, native_spec, opt, pos, search_method_opt, set_option, target_arg

SEARCH_METHODS = "name|tag|layer|component|path|id"
MAX_FIND_PAGE = 500  # the bridge clamps `go.find`'s pageSize to this
FIND_WIRE_TYPE = "go.find"


# ---- go find: one `go.find` request answers the matches' details ---------------------------

def run_find(ctx: Context, params: dict) -> Result:
    page_size = min(ctx.limit if ctx.limit and ctx.limit > 0 else 50, MAX_FIND_PAGE)
    search = {"searchMethod": f"by_{params.get('by') or 'name'}", "searchTerm": params["term"],
              "includeInactive": bool(params.get("inactive")), "pageSize": page_size}
    found = runner.call_tool(ctx, FIND_WIRE_TYPE, search).get("data") or {}
    objects = [obj for obj in found.get("objects") or [] if obj]
    text = format_result("go_list", objects, ctx) if objects else "no matches"
    hidden = found.get("totalCount", len(objects)) - len(objects)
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

native_spec("go", "get", [pos("id", type="int", help="instance id")], help="one GameObject's details")
native_spec("go", "components", [pos("id", type="int", help="instance id")],
            help="a GameObject's components with their properties")
native_spec("go", "create",
            [pos("name"), opt("parent"), opt("primitive", "primitiveType", help="Cube|Sphere|..."), opt("tag"),
             opt("layer"), opt("position", type="json", help="[x,y,z]"), opt("rotation", type="json"),
             opt("scale", type="json"), set_option("componentProperties", "Comp.field=value; repeatable")],
            help="create a GameObject")
native_spec("go", "modify",
            [_TARGET, _BY, opt("name"), opt("parent"), opt("active", "setActive", type="bool"), opt("tag"), opt("layer"),
             opt("position", type="json", help="[x,y,z]"), opt("rotation", type="json"), opt("scale", type="json"),
             set_option("componentProperties", "Comp.field=value; repeatable")],
            help="rename, reparent, toggle active, move, set component fields")
native_spec("go", "delete", [_TARGET, _BY], help="delete a GameObject")
native_spec("go", "duplicate", [_TARGET, _BY, opt("new-name", "new_name"), opt("parent")], help="duplicate a GameObject")

# ---- go match: a name pattern in one scene, inactive objects and component filters included -----


local_spec("go", "match", run_match,
           [pos("pattern", help="name pattern, case-sensitive: * any run, ? one character"),
            opt("scene", help="scene path; loaded additively for the call if it is not open (default: active scene)"),
            flag("inactive", help="include inactive objects"),
            opt("has", help="only objects with this component type on themselves"),
            opt("missing", help="only objects without this component type on themselves")],
           help="/path [comps] active|inactive for each object whose name matches")
