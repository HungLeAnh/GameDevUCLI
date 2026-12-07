"""Running C# in the Editor (wire type `exec`). A single expression is wrapped as `return <expr>;`. Shared by `exec` and `snip run`."""
from __future__ import annotations

import re
from pathlib import Path

from . import runner
from .context import Context, Result, UcliError, usage_error
from .output import render

EXEC_WIRE_TYPE = "exec"
_ERROR_LINE = re.compile(r"^Line (\d+): (.*)$")


def run_exec(ctx: Context, params: dict) -> Result:
    code = _body(params.get("code"), params.get("file"))
    request = {"code": code, "safety_checks": not params.get("unsafe")}
    try:
        reply = runner.call_tool(ctx, EXEC_WIRE_TYPE, request)
    except UcliError as exc:
        raise _with_error_lines(exc) from exc
    data = reply.get("data") or {}
    value = data.get("result") if isinstance(data, dict) else data
    return Result(True, "" if value is None else _render(value), data)


def _body(code: str | None, file: str | None) -> str:
    if file:
        try:
            return Path(file).read_text(encoding="utf-8-sig")
        except OSError as exc:
            raise usage_error(f"cannot read {file}: {exc.strerror or exc}") from exc
    if not code or not code.strip():
        raise usage_error("no code given (exec \"<code>\" or exec -f FILE)")
    return wrap_expression(code)


def wrap_expression(code: str) -> str:
    """`1+1` -> `return 1+1;`. Code with a `;` or a `return` already is a method body."""
    if ";" in code or re.search(r"\breturn\b", code):
        return code
    return f"return {code.strip()};"


def _render(value) -> str:
    return value if isinstance(value, str) else render(value)


def _with_error_lines(exc: UcliError) -> UcliError:
    """Compilation failures carry `errors: ["Line n: msg"]`; they print as `L<n>: msg` lines."""
    errors = exc.data.get("errors") if isinstance(exc.data, dict) else None
    if not errors:
        return exc
    return UcliError(str(exc), exc.exit_code, [_ERROR_LINE.sub(r"L\1: \2", str(line)) for line in errors], exc.data)
