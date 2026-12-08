"""shader: create, read, update and delete shader source files."""
from __future__ import annotations

from .dsl import native_spec, opt, pos

_NAME = pos("name", help="shader name")
_PATH = opt("path", help="folder under Assets/")

native_spec("shader", "create", [_NAME, _PATH], help="create a shader file; contents=... via key=value")
native_spec("shader", "read", [_NAME, _PATH], help="read a shader file")
native_spec("shader", "update", [_NAME, _PATH], help="overwrite a shader file; contents=... via key=value")
native_spec("shader", "delete", [_NAME, _PATH], help="delete a shader file")
