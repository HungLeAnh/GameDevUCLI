"""Shorthand for declaring specs. Groups are data: one `native_spec(...)` per command.

A native spec is a plain bridge call: its wire type (`<group>.<name>`) + params from its args. Specs that need
more than one round trip carry a `handler` (see `local_spec`).
"""
from __future__ import annotations

from typing import Callable

from ..context import Context, Result
from ..registry import Arg, Spec, register


def pos(name: str, key: str | None = None, *, type: str = "str", required: bool = True, help: str = "") -> Arg:
    return Arg(name, key, "pos", type, required=required, help=help)


def opt(name: str, key: str | None = None, *, type: str = "str", required: bool = False, default=None,
        short: str | None = None, help: str = "") -> Arg:
    return Arg(name, key, "opt", type, required=required, default=default, short=short, help=help)


def flag(name: str, key: str | None = None, *, help: str = "") -> Arg:
    return Arg(name, key, "flag", "bool", help=help)


def target_arg(help: str = "GameObject name, path or instance id") -> Arg:
    """The `target` positional most scene/asset tools start with."""
    return pos("target", help=help)


DEFAULT_SEARCH_METHODS = "by_name|by_path|by_id|by_tag"


def search_method_opt(choices_help: str = DEFAULT_SEARCH_METHODS, *, key: str = "searchMethod") -> Arg:
    """`--by by_name|...`. The wire key is the tool's own spelling: `searchMethod` for most, `search_method` for
    manage_physics (pass `key=`); the two are not interchangeable on the C# side."""
    return opt("by", key, help=choices_help)


def set_option(key: str, help: str = "field=value; repeatable; dotted names nest") -> Arg:
    """`--set Comp.field=value` (repeatable) collected into one JSON object sent under `key`."""
    return Arg("set", key, "opt", "kv", help=help)


def native_spec(group: str, name: str | None, args: list[Arg] | None = None, *, fmt: str = "auto",
                fixed: dict | None = None, help: str = "", default_timeout: float | None = None) -> Spec:
    """A command ucli's own bridge serves: the request type is the spec's `wire_type`, params come from its args."""
    spec = Spec(group=group, name=name, route="bridge", native=True, args=args or [], fixed=fixed or {}, fmt=fmt,
                help=help, default_timeout=default_timeout)
    register(spec)
    return spec


def spec_name(word: str) -> str:
    """Spec word from a snake_case name: kebab-case, one token (`bake_start` -> `bake-start`)."""
    return word.replace("_", "-")


def local_spec(group: str, name: str | None, handler: Callable[[Context, dict], Result],
               args: list[Arg] | None = None, *, help: str = "", passthrough: bool = False,
               raw_tail: bool = False) -> Spec:
    spec = Spec(group=group, name=name, route="local", args=args or [], handler=handler, help=help,
                passthrough=passthrough, raw_tail=raw_tail)
    register(spec)
    return spec


def agent_spec(group: str, name: str | None, handler: Callable[[Context, dict], Result],
               args: list[Arg] | None = None, *, help: str = "") -> Spec:
    """Runs only in the game, through the agent (no Editor-side fallback)."""
    spec = Spec(group=group, name=name, route="agent", args=args or [], handler=handler, help=help)
    register(spec)
    return spec


def dual_spec(group: str, name: str | None, handler: Callable[[Context, dict], Result],
              args: list[Arg] | None = None, *, native: bool = False, fmt: str = "auto", help: str = "") -> Spec:
    """Runs on the agent while the game plays (or on a device), else on the bridge; the handler asks
    route.resolve_route. A `native` one's bridge side is that one wire type (batchable in Edit mode)."""
    spec = Spec(group=group, name=name, route="bridge", native=native, args=args or [], fmt=fmt,
                handler=handler, help=help)
    register(spec)
    return spec
