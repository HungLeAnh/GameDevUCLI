"""reflect: look up Unity and project C# types and members (unity_reflect)."""
from __future__ import annotations

from .dsl import opt, pos, tool_group

TOOL = "unity_reflect"
action = tool_group("reflect", TOOL)

action("get_type", [pos("class", "class_name", help="type name, e.g. UnityEngine.Transform")],
            help="type summary")
action("get_member", [pos("class", "class_name"), pos("member", "member_name")],
            help="one member of a type")
action("search", [pos("query"), opt("scope", help="unity|packages|project|all")],
            help="find types by name")
