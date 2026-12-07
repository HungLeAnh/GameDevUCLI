"""so: ScriptableObject assets, created and patched through their serialized properties."""
from __future__ import annotations

from .dsl import flag, native_spec, pos

native_spec("so", "create",
            [pos("type", "typeName", help="ScriptableObject class name"),
             pos("folder", "folderPath", help="Assets/... folder"), pos("name", "assetName"), flag("overwrite")],
            help="create a ScriptableObject asset; patches=[...] via key=value")
native_spec("so", "modify", [pos("target", help="asset path"), flag("dry-run", "dryRun")],
            help="apply serialized property patches; patches=[{...}] via key=value")
