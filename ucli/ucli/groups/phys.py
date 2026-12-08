"""phys: physics settings, materials, joints, queries, rigidbodies and simulation.
2D and 3D variants share one command; pass --dimension 2d to select 2D. The search method goes out as
`search_method` (the one group that does not spell it `searchMethod`)."""
from __future__ import annotations

from .dsl import native_spec, opt, pos, search_method_opt, set_option, target_arg

_DIM = opt("dimension", help="2d|3d (default 3d)")
_TARGET = target_arg()
_BY = search_method_opt(key="search_method")
_INDEX = opt("index", "component_index", type="int", help="which component when several")
_JOINT_TYPE = opt("joint-type", "joint_type", help="fixed|hinge|spring|...")
_MAX_DISTANCE = opt("max-distance", "max_distance", type="float")

native_spec("phys", "get-settings", [_DIM], help="Physics settings")
native_spec("phys", "set-settings", [_DIM], help="Physics settings; settings={...} via key=value")
native_spec("phys", "get-collision-matrix", [_DIM], help="layer collision matrix")
native_spec("phys", "set-collision-matrix",
            [_DIM, opt("layer-a", "layer_a"), opt("layer-b", "layer_b"), opt("collide", type="bool")],
            help="layer collision pair")
native_spec("phys", "create-physics-material", [pos("name"), opt("path"), _DIM],
            help="create a physics material")
native_spec("phys", "configure-physics-material", [pos("path"), _DIM],
            help="set material friction and bounciness; properties={...} via key=value")
native_spec("phys", "assign-physics-material",
            [_TARGET, pos("material", "material_path"), _BY, opt("collider-type", "collider_type")],
            help="assign a physics material to a collider")
native_spec("phys", "add-joint",
            [_TARGET, pos("joint-type", "joint_type"), _BY, _DIM, opt("connected-body", "connected_body")],
            help="add a joint")
native_spec("phys", "configure-joint", [_TARGET, _BY, _JOINT_TYPE, _INDEX],
            help="configure a joint; motor/limits/spring/drive via key=value")
native_spec("phys", "remove-joint", [_TARGET, _BY, _JOINT_TYPE, _INDEX], help="remove a joint")
native_spec("phys", "raycast", [_DIM, _MAX_DISTANCE],
            help="first hit; origin=[...] direction=[...] via key=value")
native_spec("phys", "raycast-all", [_DIM, _MAX_DISTANCE],
            help="all hits; origin=[...] direction=[...] via key=value")
native_spec("phys", "linecast", [_DIM], help="hit along a segment; start=[...] end=[...] via key=value")
native_spec("phys", "shapecast", [_DIM, opt("shape"), _MAX_DISTANCE],
            help="sweep a shape; size/origin/direction via key=value")
native_spec("phys", "overlap", [_DIM, opt("shape"), opt("layer-mask", "layer_mask", type="int")],
            help="objects overlapping a shape; position/size via key=value")
native_spec("phys", "apply-force", [_TARGET, _BY, _DIM, opt("force-type", "force_type")],
            help="apply force; force=[...] via key=value")
native_spec("phys", "get-rigidbody", [_TARGET, _BY, _DIM], help="Rigidbody values")
native_spec("phys", "configure-rigidbody", [_TARGET, _BY, _DIM, set_option("properties")],
            help="Rigidbody fields, e.g. --set mass=2")
native_spec("phys", "validate", [opt("target"), _DIM], help="physics setup problems")
native_spec("phys", "simulate-step",
            [_DIM, opt("steps", type="int"), opt("step-size", "step_size", type="float")],
            help="advance the simulation by steps")
