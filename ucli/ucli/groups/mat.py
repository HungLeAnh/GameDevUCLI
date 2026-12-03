"""mat: materials and renderer colors (manage_material). `mat color` is the short alias of set-material-color."""
from __future__ import annotations

from .dsl import bridge_spec, opt, pos, search_method_opt, target_arg, tool_group

TOOL = "manage_material"
action = tool_group("mat", TOOL)
_MATERIAL = pos("path", "materialPath", help="Assets/... .mat")
_TARGET = target_arg()
_BY = search_method_opt()
_SLOT = opt("slot", type="int", help="renderer material slot")

action("create", [_MATERIAL, opt("shader", help="shader name, default Standard")],
            help="create a material; color=[r,g,b,a] via key=value")
action("set_material_shader_property", [_MATERIAL, pos("property")],
            help="set one shader property; value=... via key=value")
action("set_material_color", [_MATERIAL, opt("property", help="shader color property")],
            help="set a material color; color=[r,g,b,a] via key=value")
bridge_spec("mat", "color", TOOL, "set_material_color", [_MATERIAL, opt("property")],
            help="alias of set-material-color")
action("assign_material_to_renderer", [_TARGET, _MATERIAL, _BY, _SLOT],
            help="assign a material to a renderer slot")
action("set_renderer_color", [_TARGET, _BY, _SLOT, opt("mode", help="property_block|material")],
            help="set a renderer color; color=[r,g,b,a] via key=value")
action("get_material_info", [_MATERIAL], help="shader and property values of a material")
