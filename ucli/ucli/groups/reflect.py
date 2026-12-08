"""reflect: look up Unity and project C# types and members on ucli's own bridge."""
from __future__ import annotations

from .dsl import native_spec, opt, pos

native_spec("reflect", "get-type", [pos("class", "class_name", help="type name, e.g. UnityEngine.Transform")],
            help="type summary")
native_spec("reflect", "get-member", [pos("class", "class_name"), pos("member", "member_name")],
            help="one member of a type")
native_spec("reflect", "search", [pos("query"), opt("scope", help="unity|packages|project|all")],
            help="find types by name")
