"""phys: physics settings, materials, joints, queries, rigidbodies and simulation (manage_physics).
2D and 3D variants share one action; pass --dimension 2d to select 2D."""
from __future__ import annotations

from .dsl import opt, pos, search_method_opt, set_option, target_arg, tool_group

TOOL = "manage_physics"
action = tool_group("phys", TOOL)
_DIM = opt("dimension", help="2d|3d (default 3d)")
_TARGET = target_arg()
_BY = search_method_opt(key="search_method")
_INDEX = opt("index", "component_index", type="int", help="which component when several")
_JOINT_TYPE = opt("joint-type", "joint_type", help="fixed|hinge|spring|...")
_MAX_DISTANCE = opt("max-distance", "max_distance", type="float")

action("get_settings", [_DIM], help="Physics settings")
action("set_settings", [_DIM], help="Physics settings; settings={...} via key=value")
action("get_collision_matrix", [_DIM], help="layer collision matrix")
action("set_collision_matrix", [_DIM, opt("layer-a", "layer_a"), opt("layer-b", "layer_b"),
                                opt("collide", type="bool")],
            help="layer collision pair")
action("create_physics_material", [pos("name"), opt("path"), _DIM],
            help="create a physics material")
action("configure_physics_material", [pos("path"), _DIM],
            help="set material friction and bounciness; properties={...} via key=value")
action("assign_physics_material", [_TARGET, pos("material", "material_path"), _BY,
                                   opt("collider-type", "collider_type")],
            help="assign a physics material to a collider")
action("add_joint", [_TARGET, pos("joint-type", "joint_type"), _BY, _DIM,
                     opt("connected-body", "connected_body")],
            help="add a joint")
action("configure_joint", [_TARGET, _BY, _JOINT_TYPE, _INDEX],
            help="configure a joint; motor/limits/spring/drive via key=value")
action("remove_joint", [_TARGET, _BY, _JOINT_TYPE, _INDEX], help="remove a joint")
action("raycast", [_DIM, _MAX_DISTANCE],
            help="first hit; origin=[...] direction=[...] via key=value")
action("raycast_all", [_DIM, _MAX_DISTANCE],
            help="all hits; origin=[...] direction=[...] via key=value")
action("linecast", [_DIM], help="hit along a segment; start=[...] end=[...] via key=value")
action("shapecast", [_DIM, opt("shape"), _MAX_DISTANCE],
            help="sweep a shape; size/origin/direction via key=value")
action("overlap", [_DIM, opt("shape"), opt("layer-mask", "layer_mask", type="int")],
            help="objects overlapping a shape; position/size via key=value")
action("apply_force", [_TARGET, _BY, _DIM, opt("force-type", "force_type")],
            help="apply force; force=[...] via key=value")
action("get_rigidbody", [_TARGET, _BY, _DIM], help="Rigidbody values")
action("configure_rigidbody", [_TARGET, _BY, _DIM, set_option("properties")],
            help="Rigidbody fields, e.g. --set mass=2")
action("validate", [opt("target"), _DIM], help="physics setup problems")
action("simulate_step", [_DIM, opt("steps", type="int"),
                         opt("step-size", "step_size", type="float")],
            help="advance the simulation by steps")
