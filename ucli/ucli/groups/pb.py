"""pb: ProBuilder mesh creation and editing (needs com.unity.probuilder in the project). Most commands edit one mesh
(`target`) and take face, edge or vertex indices through key=value, e.g. faceIndices=[0,1]."""
from __future__ import annotations

from .dsl import native_spec, opt, pos, spec_name


def action(name: str, args, *, help: str = "") -> None:
    """One pb command, named by its snake_case word: `create_shape` is `pb create-shape`."""
    native_spec("pb", spec_name(name), args, help=help)


_MESH = [opt("target", help="ProBuilder GameObject name, path or instance id"),
         opt("by", "searchMethod", help="by_name|by_path|by_id|by_tag")]
_MESH_OR_LIST = [opt("targets", type="csv", help="comma-separated GameObject names")]

# Creation.
action("create_shape", [pos("shape", "properties.shapeType", help="Cube|Sphere|Cylinder|...")],
            help="create a ProBuilder shape; dimensions via key=value")
action("create_poly_shape", [], help="create from points; properties.points=[...] via key=value")
action("create_polygon", [], help="create a polygon; points=[...] via key=value")
action("convert_to_probuilder", _MESH, help="convert a mesh to ProBuilder")
action("combine_meshes", _MESH_OR_LIST, help="combine ProBuilder meshes")
action("merge_objects", _MESH_OR_LIST, help="merge ProBuilder objects")
action("duplicate_and_flip", _MESH, help="duplicate a mesh and flip the copy")

# Face, edge and vertex editing.
for _action in ("extrude_faces", "extrude_edges", "bevel_edges", "bridge_edges", "connect_elements",
                "delete_faces", "detach_faces", "flip_normals", "merge_faces", "subdivide", "select_faces"):
    action(_action, _MESH, help="indices via key=value, e.g. faceIndices=[0,1]")
for _action in ("merge_vertices", "weld_vertices", "split_vertices", "move_vertices", "insert_vertex",
                "append_vertices_to_edge"):
    action(_action, _MESH, help="vertex indices via key=value")

# Materials, pivot, smoothing and checks.
action("set_face_material", [*_MESH, opt("material", "materialPath")],
            help="material for the selected faces")
action("set_face_color", _MESH, help="color=[r,g,b,a] for the selected faces")
action("set_face_uvs", _MESH, help="UV settings via key=value")
action("set_pivot", _MESH, help="pivot via key=value")
action("center_pivot", _MESH, help="center the pivot on the mesh")
action("freeze_transform", _MESH, help="bake the transform into the mesh")
action("set_smoothing", _MESH, help="smoothing groups via key=value")
action("auto_smooth", _MESH, help="automatic smoothing; angle via key=value")
action("get_mesh_info", _MESH, help="vertex, face and edge counts")
action("validate_mesh", _MESH, help="mesh validation problems")
action("repair_mesh", _MESH, help="repair degenerate geometry")
