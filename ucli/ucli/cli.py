"""Entry point: global flags, command resolution, dispatch, output and exit codes."""
from __future__ import annotations

import json
import os
import sys
from pathlib import Path

from . import agent, registry, runner
from .bridge import close_all_sessions
from .context import ERROR_DETAIL_LINES, EXIT_FAILED, EXIT_UNREACHABLE, Context, Result, UcliError, usage_error
from .groups import GROUP_MODULES
from .output import truncate
from .peer import PeerError
from .project import find_project_root

_BOOL_FLAGS = {"--json": "json", "-q": "quiet", "--quiet": "quiet", "--verbose": "verbose"}
_VALUE_FLAGS = {"--max-chars": ("max_chars", int), "--limit": ("limit", int), "--port": ("port", int),
                "--timeout": ("timeout", float), "--fields": ("fields", lambda v: [f for f in v.split(",") if f])}


def main(argv: list[str] | None = None) -> int:
    argv = sys.argv[1:] if argv is None else argv
    _use_utf8_output()
    ctx = Context()
    try:
        ctx, rest = parse_globals(argv)
        rest = help_request(rest) or rest
        spec, rest = registry.resolve(rest)
        return _emit(ctx, dispatch(ctx, spec, rest))
    except UcliError as exc:
        return _report_failure(exc)
    except PeerError as exc:
        return _report_failure(runner.to_ucli_error(exc))
    except Exception as exc:  # last-resort boundary: one line instead of a traceback
        if ctx.verbose:
            raise
        return _report_failure(UcliError(f"{type(exc).__name__}: {exc}", EXIT_FAILED))
    finally:
        close_all_sessions()
        agent.close_all_sessions()


def help_request(rest: list[str]) -> list[str] | None:
    """`<group> [action] ... --help|-h` (before a bare `--`) means `help <group>`; alone it means `help`."""
    head = rest[:rest.index("--")] if "--" in rest else rest
    if not any(token in ("--help", "-h") for token in head):
        return None
    words = [token for token in head if not token.startswith("-")]
    return ["help", *words[:1]]


def parse_globals(argv: list[str]) -> tuple[Context, list[str]]:
    """Pull global flags out of argv wherever they appear (until a bare `--`); returns the rest."""
    ctx = Context(target="device" if os.environ.get("UCLI_TARGET") == "device" else "editor")
    project_arg = os.environ.get("UCLI_PROJECT")
    rest: list[str] = []
    tokens = list(argv)
    while tokens:
        token = tokens.pop(0)
        name, has_inline, inline = token.partition("=") if token.startswith("--") else (token, "", "")
        if token == "--":
            rest.append(token)
            rest.extend(tokens)
            break
        if name in _BOOL_FLAGS:
            setattr(ctx, _BOOL_FLAGS[name], True)
        elif name in _VALUE_FLAGS or name == "--project":
            value = inline if has_inline else _next_value(name, tokens)
            if name == "--project":
                project_arg = value
            else:
                _assign_converted(ctx, name, value)
        elif name in ("-d", "--device"):
            ctx.target = "device"
            ctx.device_serial = inline if has_inline else _optional_serial(tokens)
        else:
            rest.append(token)
    ctx.project_root = _resolve_project_root(project_arg)
    return ctx, rest


def dispatch(ctx: Context, spec: registry.Spec, rest: list[str]) -> Result:
    params = registry.parse_params(spec, rest)
    if spec.default_timeout and not ctx.timeout_explicit:
        ctx.timeout = spec.default_timeout
    return runner.execute(ctx, spec, params)


def _next_value(flag: str, tokens: list[str]) -> str:
    if not tokens:
        raise usage_error(f"{flag} needs a value")
    return tokens.pop(0)


def _assign_converted(ctx: Context, flag: str, text: str) -> None:
    attribute, convert = _VALUE_FLAGS[flag]
    try:
        setattr(ctx, attribute, convert(text))
        ctx.timeout_explicit = ctx.timeout_explicit or attribute == "timeout"
    except ValueError:
        raise usage_error(f"{flag}: invalid value '{text}'") from None


def _optional_serial(tokens: list[str]) -> str | None:
    """`-d` may be followed by a device serial; a command word or another flag is not one."""
    if tokens and not tokens[0].startswith("-") and tokens[0] not in GROUP_MODULES and not registry.specs_of(tokens[0]):
        return tokens.pop(0)
    return None


def _resolve_project_root(project_arg: str | None) -> Path | None:
    if project_arg is None:
        return find_project_root(Path.cwd())
    root = find_project_root(Path(project_arg))
    if root is None:
        raise UcliError(f"not a Unity project: {project_arg}", EXIT_UNREACHABLE)
    return root


def _emit(ctx: Context, result: Result) -> int:
    text = json.dumps(result.data, ensure_ascii=False) if ctx.json and result.data is not None else result.text
    text = truncate(text, ctx.max_chars)
    if text and not (ctx.quiet and result.ok):
        print(text)
    return result.exit_code


def _report_failure(error: UcliError) -> int:
    print(f"error: {error}")
    for line in error.details[:ERROR_DETAIL_LINES]:
        print(line)
    return error.exit_code


def _use_utf8_output() -> None:
    reconfigure = getattr(sys.stdout, "reconfigure", None)
    if reconfigure is not None:
        reconfigure(encoding="utf-8")


if __name__ == "__main__":
    sys.exit(main())
