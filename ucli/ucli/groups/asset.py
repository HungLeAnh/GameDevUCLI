"""asset: search, inspect and edit project assets (manage_asset)."""
from __future__ import annotations

from .dsl import bridge_spec, flag, opt, pos, set_option

_PATH = pos("path", help="Assets/...")

bridge_spec("asset", "search", "manage_asset", "search",
            [pos("pattern", "searchPattern", required=False, help="name filter or Unity search string"),
             opt("type", "filterType", help="Prefab|Scene|Material|Texture|..."), opt("path", help="folder scope"),
             opt("page", "pageNumber", type="int"), opt("page-size", "pageSize", type="int")],
            help="find assets")
bridge_spec("asset", "info", "manage_asset", "get_info", [_PATH, flag("preview", "generatePreview")],
            help="asset details")
bridge_spec("asset", "components", "manage_asset", "get_components", [_PATH], help="components on a prefab asset")
bridge_spec("asset", "create", "manage_asset", "create",
            [_PATH, pos("type", "assetType", help="Material|Folder|ScriptableObject|..."),
             set_option("properties", "property=value; repeatable")], help="create an asset")
bridge_spec("asset", "modify", "manage_asset", "modify", [_PATH, set_option("properties", "property=value; repeatable")],
            help="set asset properties")
bridge_spec("asset", "folder", "manage_asset", "create_folder", [_PATH], help="create a folder")
bridge_spec("asset", "import", "manage_asset", "import", [_PATH], help="reimport an asset")
bridge_spec("asset", "delete", "manage_asset", "delete", [_PATH], help="delete an asset")
bridge_spec("asset", "move", "manage_asset", "move", [_PATH, pos("destination")], help="move or rename an asset")
bridge_spec("asset", "duplicate", "manage_asset", "duplicate", [_PATH, pos("destination")], help="duplicate an asset")

_REFERENCES_TOOL = "ucli_assets"
REFS_DEFAULT_TIMEOUT = 180.0  # a cold GUID search over a real project takes ~70 s
bridge_spec("asset", "deps", _REFERENCES_TOOL, "deps", [_PATH, flag("recursive", help="include indirect dependencies")],
            fmt="item_list", help="assets this asset depends on")
bridge_spec("asset", "refs", _REFERENCES_TOOL, "refs",
            [_PATH, opt("in", help="narrow the search, e.g. 't:Prefab|t:Scene' (default: every text asset)")],
            fmt="item_list", default_timeout=REFS_DEFAULT_TIMEOUT,
            help="assets whose serialized data references this asset (GUID search)")
