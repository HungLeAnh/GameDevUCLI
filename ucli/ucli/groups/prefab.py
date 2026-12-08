"""prefab: inspect and edit prefab assets, save scene objects as prefabs, control the prefab stage; overrides / apply / revert / hierarchy read prefab instances."""
from __future__ import annotations

from .dsl import flag, native_spec, pos

_PATH = pos("path", "prefabPath", help="Assets/....prefab")

native_spec("prefab", "info", [_PATH], help="prefab asset info")
native_spec("prefab", "hierarchy", [_PATH], help="objects inside a prefab")
native_spec("prefab", "create",
            [pos("target", help="scene GameObject name or path"), pos("path", "prefabPath"),
             flag("overwrite", "allowOverwrite"), flag("unlink", "unlinkIfInstance"),
             flag("inactive", "searchInactive", help="search inactive objects for the target")],
            help="save a scene GameObject as a prefab")
native_spec("prefab", "open", [_PATH], help="open the prefab stage")
native_spec("prefab", "save", help="save the open prefab stage")
native_spec("prefab", "close", [flag("save", "saveBeforeClose")], help="close the prefab stage (without --save, unsaved changes are dropped)")
native_spec("prefab", "stage", help="the open prefab stage, if any")

_INSTANCE = pos("path", help="hierarchy path of an object inside a scene prefab instance, e.g. /Level/Door")
for _action, _help in (("overrides", "what the scene instance changes from its prefab"),
                       ("apply", "write the instance's overrides into the prefab asset"),
                       ("revert", "drop the instance's overrides")):
    native_spec("prefab", _action, [_INSTANCE], fmt="item_list", help=_help)
