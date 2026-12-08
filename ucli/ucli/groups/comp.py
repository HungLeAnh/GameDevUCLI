"""comp: add, remove and set components on GameObjects (served by ucli's own bridge)."""
from __future__ import annotations

from .dsl import native_spec, opt, pos, search_method_opt, set_option, target_arg

_TARGET = target_arg("name, path or instance id")
_TYPE = pos("type", "componentType", help="component type name")
_BY = search_method_opt()

native_spec("comp", "add", [_TARGET, _TYPE, _BY, set_option("properties", "field=value; repeatable")],
            help="add a component, optionally setting fields")
native_spec("comp", "remove", [_TARGET, _TYPE, _BY, opt("index", "componentIndex", type="int", help="which one when several")],
            help="remove a component")
native_spec("comp", "set", [_TARGET, _TYPE, _BY, opt("index", "componentIndex", type="int"),
                            set_option("properties", "field=value; repeatable")],
            help="set component fields")
