"""comp: add, remove and set components on GameObjects (served by ucli's own bridge)."""
from __future__ import annotations

from ..scenebulk import run_ensure
from .dsl import flag, local_spec, native_spec, opt, pos, search_method_opt, set_option, target_arg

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

# ---- comp ensure: one component on every object matching a pattern, in one call ----------------------


local_spec("comp", "ensure", run_ensure,
           [pos("type", help="component type name"),
            opt("match", required=True, help="name pattern, case-sensitive: * any run, ? one character"),
            opt("scene", help="scene path; loaded additively for the call if it is not open (default: active scene)"),
            flag("inactive", help="include inactive objects"),
            set_option("set", "field=value; repeatable; plain fields or properties"),
            flag("save", help="save the scene afterwards (and close it if ucli opened it)")],
           help="add the component where missing, set its fields; one line per object + a summary")
