"""editor: play mode, undo/redo, active tool, and the Editor's current state (served by ucli's own bridge)."""
from __future__ import annotations

from .dsl import native_spec, pos

for _name, _help in (("play", "enter Play mode"), ("pause", "toggle pause"), ("stop", "leave Play mode"),
                     ("undo", "Undo.PerformUndo"), ("redo", "Undo.PerformRedo")):
    native_spec("editor", _name, help=_help)

native_spec("editor", "tool", [pos("name", "toolName", help="View|Move|Rotate|Scale|Rect|Transform")],
            help="set the active scene tool")
native_spec("editor", "state", fmt="editor_state", help="ready/busy, play, compiling, active scene")
native_spec("editor", "windows", help="open editor windows")
native_spec("editor", "selection", help="current selection")
