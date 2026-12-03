"""prefab: inspect and edit prefab assets, prefab stage control (manage_prefabs, get_prefab_stage)."""
from __future__ import annotations

from .dsl import bridge_spec, flag, opt, pos

_PATH = pos("path", "prefabPath", help="Assets/....prefab")

bridge_spec("prefab", "info", "manage_prefabs", "get_info", [_PATH], help="prefab asset info")
bridge_spec("prefab", "hierarchy", "manage_prefabs", "get_hierarchy", [_PATH], help="objects inside a prefab")
bridge_spec("prefab", "create", "manage_prefabs", "create_from_gameobject",
            [pos("target", help="scene GameObject name or path"), pos("path", "prefabPath"),
             flag("overwrite", "allowOverwrite"), flag("unlink", "unlinkIfInstance"),
             flag("inactive", "searchInactive", help="search inactive objects for the target")],
            help="save a scene GameObject as a prefab")
bridge_spec("prefab", "open", "manage_prefabs", "open_prefab_stage", [_PATH], help="open the prefab stage")
bridge_spec("prefab", "save", "manage_prefabs", "save_prefab_stage", help="save the open prefab stage")
bridge_spec("prefab", "close", "manage_prefabs", "close_prefab_stage",
            [flag("save", "saveBeforeClose")], help="close the prefab stage")
bridge_spec("prefab", "stage", "get_prefab_stage", help="the open prefab stage, if any")

_INSTANCE = pos("path", help="hierarchy path of an object inside a scene prefab instance, e.g. /Level/Door")
for _action, _help in (("overrides", "what the scene instance changes from its prefab"),
                       ("apply", "write the instance's overrides into the prefab asset"),
                       ("revert", "drop the instance's overrides")):
    bridge_spec("prefab", _action, "ucli_prefab", _action, [_INSTANCE], fmt="item_list", help=_help)
