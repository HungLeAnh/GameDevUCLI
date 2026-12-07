"""Declarative command specs: the single source of truth for parsing, dispatch and help.

Parsers are built lazily, for one spec at a time, only when that spec is about to run.
"""
from __future__ import annotations

import copy
import json
from dataclasses import dataclass, field
from typing import Any, Callable, Literal

from .context import Context, Result, UcliError, usage_error

Route = Literal["bridge", "agent", "local"]


@dataclass
class Arg:
    name: str                      # CLI name: positional metavar or --name
    key: str | None                # parameter key sent to the tool (dotted = nested); None -> name
    kind: Literal["pos", "opt", "flag"]
    type: Literal["str", "int", "float", "bool", "json", "csv", "kv"]
    required: bool = False
    default: Any = None
    help: str = ""
    short: str | None = None       # optional one-letter alias for opts/flags, e.g. "f" for -f
    # type "kv" is a repeatable option: `--set A.b=1 --set c=x` becomes {"A": {"b": 1}, "c": "x"} under the key

    @property
    def dest(self) -> str:
        return self.name.replace("-", "_")

    @property
    def param_key(self) -> str:
        return self.key or self.name


@dataclass
class Spec:
    group: str                     # first word; for a top-level command this is the command itself
    name: str | None               # second word; None for a top-level command
    route: Route
    tool: str | None = None        # bridge tool; None for `call` (tool comes from the arguments)
    action: str | None = None      # sent as params["action"]
    args: list[Arg] = field(default_factory=list)
    fixed: dict = field(default_factory=dict)
    fmt: str = "auto"
    help: str = ""
    handler: Callable[[Context, dict], Result] | None = None
    passthrough: bool = False      # everything after a bare `--` is handed to the handler untouched as "passthrough"
    raw_tail: bool = False         # no parsing at all: every remaining token is handed over as params["argv"]
    default_timeout: float | None = None  # seconds for a command that is slow by nature; --timeout still wins
    native: bool = False           # served by ucli's own bridge: the request type is `wire_type`, no `tool` or `action`

    @property
    def wire_type(self) -> str:
        """The request `type` on ucli's own bridge: the command itself, `<group>.<name>`, or `<group>` alone."""
        return f"{self.group}.{self.name}" if self.name else self.group


_specs: dict[tuple[str, str | None], Spec] = {}


def register(spec: Spec) -> None:
    key = (spec.group, spec.name)
    if key in _specs:
        raise ValueError(f"spec '{' '.join(word for word in key if word)}' is registered twice")
    _specs[key] = spec


def find(group: str, name: str | None) -> Spec | None:
    return _specs.get((group, name))


def groups() -> list[str]:
    return list(dict.fromkeys(group for group, _ in _specs))


def specs_of(group: str) -> list[Spec]:
    """A group's specs, the bare top-level command first."""
    return sorted((s for (g, _), s in _specs.items() if g == group), key=lambda s: s.name or "")


def resolve(argv: list[str]) -> tuple[Spec, list[str]]:
    """Pick the spec for `group [action] ...` from argv; returns it with the remaining arguments."""
    from .groups import load_group  # lazy: only the needed group module is imported

    if not argv:
        raise usage_error("no command given (see: ucli help)")
    word = argv[0]
    load_group(word)
    if len(argv) > 1 and (spec := find(word, argv[1])):
        return spec, argv[2:]
    if spec := find(word, None):
        return spec, argv[1:]
    if specs_of(word):
        action = argv[1] if len(argv) > 1 else ""
        raise usage_error(f"unknown action '{word} {action}' (see: ucli help {word})")
    raise usage_error(f"unknown command '{word}' (see: ucli help)")


def parse_params(spec: Spec, rest: list[str]) -> dict:
    """Parse the arguments after the command words into the parameter dict for the spec."""
    if spec.raw_tail:
        return {"argv": list(rest)}
    rest, passthrough = _split_passthrough(spec, rest)
    namespace, extra = build_parser(spec).parse_known_args(rest)
    params = build_params(spec, namespace, extra)
    if spec.passthrough:
        params["passthrough"] = passthrough
    return params


def _split_passthrough(spec: Spec, rest: list[str]) -> tuple[list[str], list[str]]:
    if not spec.passthrough or "--" not in rest:
        return rest, []
    cut = rest.index("--")
    return rest[:cut], rest[cut + 1:]


def build_params(spec: Spec, ns: Any, extra: list[str]) -> dict:
    params = copy.deepcopy(spec.fixed)
    if spec.action:
        params.setdefault("action", spec.action)
    for arg in spec.args:
        value = getattr(ns, arg.dest, None)
        if value is None or (arg.kind == "flag" and value is False):
            continue
        set_nested(params, arg.param_key, _decode(arg, value))
    for token in extra:
        key, value = _split_pair(token)
        set_nested(params, key, coerce_value(value))
    return params


def coerce_value(text: str) -> Any:
    """JSON when valid ('3' -> 3, 'true' -> True, '[1]' -> [1]); otherwise the string itself."""
    try:
        return json.loads(text)
    except ValueError:
        return text


def set_nested(target: dict, dotted_key: str, value: Any) -> None:
    *parents, leaf = dotted_key.split(".")
    node = target
    for part in parents:
        node = node.setdefault(part, {})
        if not isinstance(node, dict):
            raise usage_error(f"'{dotted_key}' conflicts with a non-object value at '{part}'")
    node[leaf] = value


def usage_line(spec: Spec) -> str:
    words = [spec.group] + ([spec.name] if spec.name else [])
    for arg in spec.args:
        if arg.kind == "pos":
            words.append(f"<{arg.name}>" if arg.required else f"[{arg.name}]")
        else:
            option = f"--{arg.name}" + (" X" if arg.kind == "opt" else "")
            words.append(option if arg.required else f"[{option}]")
    return " ".join(words)


def build_parser(spec: Spec):
    import argparse

    class _SpecParser(argparse.ArgumentParser):
        def error(self, message: str):
            raise usage_error(message)

    parser = _SpecParser(prog=usage_line(spec), add_help=False, allow_abbrev=False)
    for arg in spec.args:
        _add_argument(parser, arg)
    return parser


def _add_argument(parser, arg: Arg) -> None:
    if arg.kind == "pos":
        parser.add_argument(arg.dest, nargs=None if arg.required else "?", type=_converter(arg),
                            default=arg.default, metavar=arg.name)
        return
    names = [f"--{arg.name}"] + ([f"-{arg.short}"] if arg.short else [])
    if arg.kind == "flag":
        parser.add_argument(*names, dest=arg.dest, action="store_true", default=bool(arg.default))
    else:
        action = "append" if arg.type == "kv" else "store"
        parser.add_argument(*names, dest=arg.dest, action=action, type=_converter(arg), default=arg.default,
                            required=arg.required, metavar="KEY=VALUE" if arg.type == "kv" else arg.name.upper())


def _converter(arg: Arg) -> Callable[[str], Any]:
    return {"int": int, "float": float, "bool": _parse_bool}.get(arg.type, str)


def _parse_bool(text: str) -> bool:
    lowered = text.strip().lower()
    if lowered in ("1", "true", "yes", "on"):
        return True
    if lowered in ("0", "false", "no", "off"):
        return False
    raise ValueError(f"not a boolean: {text}")


def _decode(arg: Arg, value: Any) -> Any:
    if arg.type == "csv":
        return [part.strip() for part in str(value).split(",") if part.strip()]
    if arg.type == "kv":
        return _decode_pairs(arg, value)
    if arg.type == "json":
        try:
            return json.loads(value)
        except ValueError as exc:
            raise usage_error(f"--{arg.name}: invalid JSON ({exc})") from None
    return value


def _decode_pairs(arg: Arg, tokens: list[str]) -> dict:
    pairs: dict = {}
    for token in tokens:
        try:
            key, value = _split_pair(token)
        except UcliError:
            raise usage_error(f"--{arg.name}: expected key=value, got '{token}'") from None
        set_nested(pairs, key, coerce_value(value))
    return pairs


def _split_pair(token: str) -> tuple[str, str]:
    key, separator, value = token.partition("=")
    if not separator or not key or key.startswith("-"):
        raise usage_error(f"unrecognized argument '{token}' (extra parameters are key=value)")
    return key, value
