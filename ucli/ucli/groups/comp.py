"""comp: add, remove and set components on GameObjects (manage_components)."""
from __future__ import annotations

from .dsl import bridge_spec, opt, pos, search_method_opt, set_option, target_arg

_TARGET = target_arg("name, path or instance id")
_TYPE = pos("type", "componentType", help="component type name")
_BY = search_method_opt()

bridge_spec("comp", "add", "manage_components", "add",
            [_TARGET, _TYPE, _BY, set_option("properties", "field=value; repeatable")],
            help="add a component, optionally setting fields")
bridge_spec("comp", "remove", "manage_components", "remove",
            [_TARGET, _TYPE, _BY, opt("index", "componentIndex", type="int", help="which one when several")],
            help="remove a component")
bridge_spec("comp", "set", "manage_components", "set_property",
            [_TARGET, _TYPE, _BY, opt("index", "componentIndex", type="int"),
             set_option("properties", "field=value; repeatable")],
            help="set component fields")
