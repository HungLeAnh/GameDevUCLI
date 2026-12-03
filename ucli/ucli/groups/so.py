"""so: ScriptableObject assets, created and patched through their serialized properties (manage_scriptable_object)."""
from __future__ import annotations

from .dsl import flag, pos, tool_group

TOOL = "manage_scriptable_object"
action = tool_group("so", TOOL)

action("create",
            [pos("type", "typeName", help="ScriptableObject class name"),
             pos("folder", "folderPath", help="Assets/... folder"), pos("name", "assetName"), flag("overwrite")],
            help="create a ScriptableObject asset; patches=[...] via key=value")
action("modify", [pos("target", help="asset path"), flag("dry-run", "dryRun")],
            help="apply serialized property patches; patches=[{...}] via key=value")
