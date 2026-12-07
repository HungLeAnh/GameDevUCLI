"""script: read, create, validate and delete C# scripts."""
from __future__ import annotations

from .dsl import native_spec, opt, pos

_NAME = pos("name", help="script name without .cs")
_FOLDER = opt("path", help="folder under Assets/")

native_spec("script", "read", [_NAME, _FOLDER], help="script source")
native_spec("script", "create",
            [_NAME, _FOLDER, opt("contents"), opt("script-type", "scriptType", help="MonoBehaviour|ScriptableObject|..."),
             opt("namespace")], help="create a script")
native_spec("script", "validate", [_NAME, _FOLDER, opt("level", help="basic|standard|comprehensive|strict")],
            help="check a script for errors")
native_spec("script", "sha", [_NAME, _FOLDER], help="script content hash")
native_spec("script", "delete", [_NAME, _FOLDER], help="delete a script")
