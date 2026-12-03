"""editor: play mode, undo/redo, active tool, and the Editor's current state (manage_editor + state resources)."""
from __future__ import annotations

from .dsl import bridge_spec, pos

for _name, _help in (("play", "enter Play mode"), ("pause", "toggle pause"), ("stop", "leave Play mode"),
                     ("undo", "Undo.PerformUndo"), ("redo", "Undo.PerformRedo")):
    bridge_spec("editor", _name, "manage_editor", _name, help=_help)

bridge_spec("editor", "tool", "manage_editor", "set_active_tool",
            [pos("name", "toolName", help="View|Move|Rotate|Scale|Rect|Transform")], help="set the active scene tool")
bridge_spec("editor", "state", "get_editor_state", fmt="editor_state", help="ready/busy, play, compiling, active scene")
bridge_spec("editor", "windows", "get_windows", help="open editor windows")
bridge_spec("editor", "selection", "get_selection", help="current selection")
