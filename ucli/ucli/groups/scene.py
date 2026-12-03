"""scene: open scenes, the hierarchy as an indented tree, load/save (manage_scene)."""
from __future__ import annotations

from .. import runner
from ..context import Context, Result, UcliError
from ..output import format_result
from .dsl import bridge_spec, local_spec, opt, pos

DEFAULT_TREE_DEPTH = 2
HIERARCHY_PAGE_SIZE = 200


# ---- scene tree: one hierarchy level per round trip ---------------------------------------

def run_tree(ctx: Context, params: dict) -> Result:
    depth = max(1, int(params.get("depth") or DEFAULT_TREE_DEPTH))
    root = params.get("root")
    level = _root_nodes(ctx, root) if root else _children_of(ctx, None)
    nodes = [_node(item) for item in level]
    _expand(ctx, nodes, depth - 1)
    return Result(True, format_result("tree", nodes, ctx), nodes)


def _root_nodes(ctx: Context, path: str) -> list[dict]:
    found = runner.call_tool(ctx, "find_gameobjects", {"searchMethod": "by_path", "searchTerm": path,
                                                       "includeInactive": True, "pageSize": 1})
    ids = (found.get("data") or {}).get("instanceIDs") or []
    if not ids:
        raise UcliError(f"no GameObject at '{path}'")
    summary = runner.call_tool(ctx, "get_gameobject", {"id": ids[0]}).get("data") or {}
    return [{"name": summary.get("name"), "instanceID": ids[0], "activeSelf": summary.get("active", True),
             "componentTypes": summary.get("componentTypes"), "childCount": len(summary.get("children") or [])}]


def _children_of(ctx: Context, parent: int | str | None) -> list[dict]:
    """Items of one hierarchy page (roots when parent is None); a truncated page ends with a marker item."""
    params = {"action": "get_hierarchy", "pageSize": HIERARCHY_PAGE_SIZE}
    if parent is not None:
        params["parent"] = parent
    page = runner.call_tool(ctx, "manage_scene", params).get("data") or {}
    items = list(page.get("items") or [])
    if page.get("truncated"):
        items.append({"_more": page.get("total", 0) - len(items)})
    return items


def _node(item: dict) -> dict:
    if "_more" in item:
        return {"name": f"… +{item['_more']} more", "_marker": True}
    return {"name": item.get("name"), "components": item.get("componentTypes"), "active": item.get("activeSelf", True),
            "_id": item.get("instanceID"), "_child_count": item.get("childCount", 0), "children": []}


def _expand(ctx: Context, nodes: list[dict], levels_left: int) -> None:
    """Fill `children` of every node that has some, one batch of get_hierarchy calls per level."""
    parents = [n for n in nodes if n.get("_child_count")]
    if levels_left <= 0 or not parents:
        return
    commands = [{"tool": "manage_scene", "params": {"action": "get_hierarchy", "parent": n["_id"],
                                                    "pageSize": HIERARCHY_PAGE_SIZE}} for n in parents]
    next_level: list[dict] = []
    for parent, outcome in zip(parents, runner.call_batch(ctx, commands)):
        page = (outcome or {}).get("data") or {}
        parent["children"] = [_node(item) for item in page.get("items") or []]
        if page.get("truncated"):
            parent["more"] = page.get("total", 0) - len(parent["children"])
        next_level.extend(parent["children"])
    _expand(ctx, next_level, levels_left - 1)


local_spec("scene", "tree", run_tree,
           [opt("depth", type="int", help=f"levels to show (default {DEFAULT_TREE_DEPTH})"),
            opt("root", help="start at this GameObject path, e.g. Canvas/Panel")],
           help="indented hierarchy: name [Comp1,Comp2] (inactive)")

bridge_spec("scene", "active", "manage_scene", "get_active", help="active scene name/path")
bridge_spec("scene", "list", "manage_scene", "get_loaded_scenes", help="loaded scenes")
bridge_spec("scene", "build", "manage_scene", "get_build_settings", help="scenes in the build settings")
bridge_spec("scene", "load", "manage_scene", "load",
            [pos("path", required=False, help="Assets/... scene path"), opt("name"), opt("build-index", "buildIndex", type="int"),
             opt("additive", type="bool")], help="open a scene")
bridge_spec("scene", "save", "manage_scene", "save", [opt("path")], help="save the active scene")
bridge_spec("scene", "create", "manage_scene", "create", [pos("name"), opt("path", help="folder under Assets/")],
            help="create a new scene")
