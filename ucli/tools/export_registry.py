"""Write rs/registry.json: every command spec, as the CLI registers it, for the Rust build (`ucli-rs`).

The Rust binary embeds this file and drives its argument parser, its help and its generic bridge execution from it, so
it must be regenerated whenever a spec (or a template it exports) changes (tests/test_export_registry.py fails until it is):

    python tools/export_registry.py [--out FILE]

Specs are listed in the order the CLI registers them for `ucli help` (the core group first, then every group module).
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

PACKAGE_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_OUT = PACKAGE_ROOT / "rs" / "registry.json"
FORMAT_VERSION = 1


def export() -> dict:
    sys.path.insert(0, str(PACKAGE_ROOT))
    from ucli import cli  # noqa: F401  (the imports the CLI makes before it resolves a command)
    from ucli import loader, registry

    loader.load_group("help")  # `ucli help` resolves `help` first, then loads every group
    loader.load_all()
    return {
        "version": FORMAT_VERSION,
        "group_words": list(loader.GROUP_MODULES),
        "specs": [_spec(spec) for spec in registry._specs.values()],
        "templates": _templates(),
    }


def _templates() -> dict:
    """Text the handlers send verbatim (the C# bodies of `go match` / `comp ensure`, the `config init` example), so the Rust build sends the
    same bytes without a second copy to keep in step."""
    from ucli import scenebulk
    from ucli.groups import meta

    return {"scenebulk_prelude": scenebulk._PRELUDE, "scenebulk_match": scenebulk._MATCH,
            "scenebulk_ensure": scenebulk._ENSURE, "config_example": meta.CONFIG_EXAMPLE}


def _spec(spec) -> dict:
    return {
        "group": spec.group,
        "name": spec.name,
        "route": spec.route,
        "native": spec.native,
        "wire_type": spec.wire_type,
        "has_handler": spec.handler is not None,
        "handler": _handler_name(spec.handler),
        "args": [_arg(arg) for arg in spec.args],
        "fixed": spec.fixed,
        "fmt": spec.fmt,
        "help": spec.help,
        "passthrough": spec.passthrough,
        "raw_tail": spec.raw_tail,
        "default_timeout": spec.default_timeout,
    }


def _handler_name(handler) -> str | None:
    """`module.function` of a handler (a functools.partial names the function it wraps); None without one."""
    if handler is None:
        return None
    target = getattr(handler, "func", handler)
    return f"{target.__module__}.{getattr(target, '__qualname__', type(target).__name__)}"


def _arg(arg) -> dict:
    return {
        "name": arg.name,
        "key": arg.key,
        "kind": arg.kind,
        "type": arg.type,
        "required": arg.required,
        "default": arg.default,
        "short": arg.short,
        "help": arg.help,
    }


def render(payload: dict) -> str:
    return json.dumps(payload, indent=1, ensure_ascii=False) + "\n"


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--out", type=Path, default=DEFAULT_OUT)
    parser.add_argument("--stdout", action="store_true", help="print instead of writing the file")
    args = parser.parse_args()
    text = render(export())
    if args.stdout:
        sys.stdout.buffer.write(text.encode("utf-8"))
        return
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(text, encoding="utf-8", newline="\n")
    print(f"wrote {len(json.loads(text)['specs'])} specs to {args.out}")


if __name__ == "__main__":
    main()
