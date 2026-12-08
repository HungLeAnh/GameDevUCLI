"""scene: open scenes, the hierarchy as an indented tree, load/save (served by ucli's own bridge)."""
from __future__ import annotations

from .. import runner
from ..context import Context, Result
from ..output import format_result
from .dsl import local_spec, native_spec, opt, pos

DEFAULT_TREE_DEPTH = 2
HIERARCHY_PAGE_SIZE = 200
HIERARCHY_WIRE_TYPE = "scene.hierarchy"


# ---- scene tree: one `scene.hierarchy` request answers every level -------------------------

def run_tree(ctx: Context, params: dict) -> Result:
    request = {"depth": max(1, int(params.get("depth") or DEFAULT_TREE_DEPTH)), "pageSize": HIERARCHY_PAGE_SIZE}
    if params.get("root"):
        request["root"] = params["root"]
    page = runner.call_tool(ctx, HIERARCHY_WIRE_TYPE, request).get("data") or {}
    nodes = [_node(item) for item in page.get("nodes") or []]
    if page.get("truncated"):
        nodes.append({"name": f"… +{page.get('total', 0) - len(nodes)} more", "_marker": True})
    return Result(True, format_result("tree", nodes, ctx), nodes)


def _node(item: dict) -> dict:
    node = {"name": item.get("name"), "components": item.get("componentTypes"), "active": item.get("activeSelf", True),
            "_id": item.get("instanceID"), "_child_count": item.get("childCount", 0),
            "children": [_node(child) for child in item.get("children") or []]}
    if item.get("moreChildren"):
        node["more"] = item["moreChildren"]
    return node


local_spec("scene", "tree", run_tree,
           [opt("depth", type="int", help=f"levels to show (default {DEFAULT_TREE_DEPTH})"),
            opt("root", help="start at this GameObject path, e.g. Canvas/Panel")],
           help="indented hierarchy: name [Comp1,Comp2] (inactive)")

native_spec("scene", "active", help="active scene name/path")
native_spec("scene", "list", help="loaded scenes")
native_spec("scene", "build", help="scenes in the build settings")
native_spec("scene", "load",
            [pos("path", required=False, help="Assets/... scene path"), opt("name"),
             opt("build-index", "buildIndex", type="int"), opt("additive", type="bool")], help="open a scene")
native_spec("scene", "save", [opt("path")], help="save the active scene")
native_spec("scene", "create", [pos("name"), opt("path", help="folder under Assets/")], help="create a new scene")
