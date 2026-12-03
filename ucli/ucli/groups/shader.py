"""shader: create, read, update and delete shader source files (manage_shader)."""
from __future__ import annotations

from .dsl import opt, pos, tool_group

TOOL = "manage_shader"
action = tool_group("shader", TOOL)
_NAME = pos("name", help="shader name")
_PATH = opt("path", help="folder under Assets/")

action("create", [_NAME, _PATH], help="create a shader file; contents=... via key=value")
action("read", [_NAME, _PATH], help="read a shader file")
action("update", [_NAME, _PATH], help="overwrite a shader file; contents=... via key=value")
action("delete", [_NAME, _PATH], help="delete a shader file")
