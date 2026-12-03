"""script: read, create, validate and delete C# scripts (manage_script)."""
from __future__ import annotations

from .dsl import bridge_spec, opt, pos

_NAME = pos("name", help="script name without .cs")
_FOLDER = opt("path", help="folder under Assets/")

bridge_spec("script", "read", "manage_script", "read", [_NAME, _FOLDER], help="script source")
bridge_spec("script", "create", "manage_script", "create",
            [_NAME, _FOLDER, opt("contents"), opt("script-type", "scriptType", help="MonoBehaviour|ScriptableObject|..."),
             opt("namespace")], help="create a script")
bridge_spec("script", "validate", "manage_script", "validate",
            [_NAME, _FOLDER, opt("level", help="basic|standard|comprehensive|strict")], help="check a script for errors")
bridge_spec("script", "sha", "manage_script", "get_sha", [_NAME, _FOLDER], help="script content hash")
bridge_spec("script", "delete", "manage_script", "delete", [_NAME, _FOLDER], help="delete a script")
