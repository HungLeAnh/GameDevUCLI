"""asset: search, inspect and edit project assets."""
from __future__ import annotations

from .dsl import flag, native_spec, opt, pos, set_option

_PATH = pos("path", help="Assets/...")

native_spec("asset", "search",
            [pos("pattern", "searchPattern", required=False, help="name filter or Unity search string"),
             opt("type", "filterType", help="Prefab|Scene|Material|Texture|..."), opt("path", help="folder scope"),
             opt("page", "pageNumber", type="int"), opt("page-size", "pageSize", type="int")],
            help="find assets")
native_spec("asset", "info", [_PATH, flag("preview", "generatePreview")], help="asset details")
native_spec("asset", "components", [_PATH], help="components on a prefab asset")
native_spec("asset", "create",
            [_PATH, pos("type", "assetType", help="Material|Folder|PhysicsMaterial|<ScriptableObject class>"),
             set_option("properties", "property=value; repeatable")], help="create an asset")
native_spec("asset", "modify", [_PATH, set_option("properties", "property=value; repeatable")], help="set asset properties")
native_spec("asset", "folder", [_PATH], help="create a folder")
native_spec("asset", "import", [_PATH], help="reimport an asset")
native_spec("asset", "delete", [_PATH], help="delete an asset (to the OS trash)")
native_spec("asset", "move", [_PATH, pos("destination")], help="move or rename an asset")
native_spec("asset", "duplicate", [_PATH, pos("destination")], help="duplicate an asset")

REFS_DEFAULT_TIMEOUT = 180.0  # a cold GUID search over a real project takes ~70 s
native_spec("asset", "deps", [_PATH, flag("recursive", help="include indirect dependencies")],
            fmt="item_list", help="assets this asset depends on")
native_spec("asset", "refs",
            [_PATH, opt("in", help="narrow the search, e.g. 't:Prefab|t:Scene' (default: every text asset)")],
            fmt="item_list", default_timeout=REFS_DEFAULT_TIMEOUT,
            help="assets whose serialized data references this asset (GUID search)")
