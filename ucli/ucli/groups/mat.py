"""mat: materials and renderer colors. `mat color` is the short alias of set-material-color."""
from __future__ import annotations

from .dsl import native_spec, opt, pos, search_method_opt, target_arg

_MATERIAL = pos("path", "materialPath", help="Assets/... .mat")
_TARGET = target_arg()
_BY = search_method_opt()
_SLOT = opt("slot", type="int", help="renderer material slot")

native_spec("mat", "create", [_MATERIAL, opt("shader", help="shader name, default Standard")],
            help="create a material; color=[r,g,b,a] via key=value")
native_spec("mat", "set-material-shader-property", [_MATERIAL, pos("property")],
            help="set one shader property; value=... via key=value")
native_spec("mat", "set-material-color", [_MATERIAL, opt("property", help="shader color property")],
            help="set a material color; color=[r,g,b,a] via key=value")
native_spec("mat", "color", [_MATERIAL, opt("property")], help="alias of set-material-color")
native_spec("mat", "assign-material-to-renderer", [_TARGET, _MATERIAL, _BY, _SLOT],
            help="assign a material to a renderer slot")
native_spec("mat", "set-renderer-color", [_TARGET, _BY, _SLOT, opt("mode", help="property_block|material")],
            help="set a renderer color; color=[r,g,b,a] via key=value")
native_spec("mat", "get-material-info", [_MATERIAL], help="shader and property values of a material")
