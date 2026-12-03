"""Compact text rendering. Pure functions plus a small formatter registry; a leaf used by cli/runner only."""
from __future__ import annotations

from typing import Any, Callable

from .context import Context, usage_error

DEFAULT_LIMIT = 50
INDENT = "  "
VECTOR_KEYS = ("x", "y", "z", "w")

Formatter = Callable[[Any, Context], str]
_formatters: dict[str, Formatter] = {}


# ---- formatter registry --------------------------------------------------------------------

def register_formatter(name: str, fn: Formatter) -> None:
    _formatters[name] = fn


def format_result(name: str, data: Any, ctx: Context) -> str:
    formatter = _formatters.get(name) or _named_formatter(name)
    return formatter(data, ctx)


def _named_formatter(name: str) -> Formatter:
    """The Editor formatters register on import of `formatters`; load it on the first lookup that misses, so
    nothing pays for it before a result is actually formatted (and groups need no side-effect import)."""
    from . import formatters  # noqa: F401  (registers the named formatters)
    try:
        return _formatters[name]
    except KeyError:
        raise usage_error(f"unknown formatter '{name}'") from None


# ---- generic rendering ---------------------------------------------------------------------

def render(data: Any, *, fields: list[str] | None = None, limit: int | None = None) -> str:
    """One fact per line; drops nulls and empties; collapses long arrays; vectors print as (x,y,z).
    `limit` None means the default cap (50); 0 or less means unlimited."""
    if _is_empty(data):
        return ""
    return "\n".join(_lines(_pick_fields(data, fields), _line_cap(limit), 0))


def limit_lines(lines: list[str], limit: int | None) -> list[str]:
    """Cap a listing at `limit` lines (None: the default 50; 0 or less: unlimited) with a `… +N more` footer."""
    cap = _line_cap(limit)
    if cap is None or len(lines) <= cap:
        return lines
    return lines[:cap] + [f"… +{len(lines) - cap} more (--limit)"]


def _line_cap(limit: int | None) -> int | None:
    return DEFAULT_LIMIT if limit is None else (limit if limit > 0 else None)


def truncate(text: str, max_chars: int | None) -> str:
    if max_chars is None or max_chars <= 0 or len(text) <= max_chars:
        return text
    return f"{text[:max_chars]}\n… truncated {len(text) - max_chars} more chars (--max-chars)"


def fmt_number(value: int | float) -> str:
    if isinstance(value, float):
        if value == int(value) and abs(value) < 1e15:
            return str(int(value))
        return f"{value:.6f}".rstrip("0").rstrip(".")
    return str(value)


def fmt_vec(vector: Any) -> str:
    components = [vector[k] for k in VECTOR_KEYS if k in vector] if isinstance(vector, dict) else list(vector)
    return "(" + ",".join(fmt_number(c) for c in components) + ")"


def fmt_scalar(value: Any) -> str:
    if isinstance(value, bool):
        return "true" if value else "false"
    if isinstance(value, (int, float)):
        return fmt_number(value)
    return str(value)


def _is_number(value: Any) -> bool:
    return isinstance(value, (int, float)) and not isinstance(value, bool)


def _is_vector(value: Any) -> bool:
    if not isinstance(value, dict) or not {"x", "y"} <= value.keys() or not set(value) <= set(VECTOR_KEYS):
        return False
    return all(_is_number(v) for v in value.values())


def _is_empty(value: Any) -> bool:
    return value is None or (isinstance(value, (str, list, dict)) and len(value) == 0)


def _is_inline(value: Any) -> bool:
    return (not isinstance(value, (dict, list)) and "\n" not in str(value)) or _is_vector(value)


def _inline(value: Any) -> str:
    return fmt_vec(value) if _is_vector(value) else fmt_scalar(value)


def _pick_fields(data: Any, fields: list[str] | None) -> Any:
    if not fields:
        return data
    if isinstance(data, dict):
        return {k: data[k] for k in fields if k in data}
    if isinstance(data, list):
        return [_pick_fields(item, fields) if isinstance(item, dict) else item for item in data]
    return data


def _lines(value: Any, cap: int | None, depth: int) -> list[str]:
    pad = INDENT * depth
    if isinstance(value, dict) and not _is_vector(value):
        return _dict_lines(value, cap, depth)
    if isinstance(value, list):
        return _list_lines(value, cap, depth)
    if _is_inline(value):
        return [pad + _inline(value)] if depth else [_inline(value)]
    return [pad + line for line in str(value).splitlines()]


def _dict_lines(mapping: dict, cap: int | None, depth: int) -> list[str]:
    pad = INDENT * depth
    lines: list[str] = []
    for key, value in mapping.items():
        if _is_empty(value):
            continue
        if _is_inline(value):
            lines.append(f"{pad}{key}: {_inline(value)}")
        else:
            lines.append(f"{pad}{key}:")
            lines.extend(_lines(value, cap, depth + 1))
    return lines


def _list_lines(items: list, cap: int | None, depth: int) -> list[str]:
    pad = INDENT * depth
    shown = [item for item in items if not _is_empty(item)]
    hidden = 0
    if cap is not None and len(shown) > cap:
        hidden = len(shown) - cap
        shown = shown[:cap]
    lines = [pad + _list_item(item, cap, depth) for item in shown]
    lines = [line for entry in lines for line in entry.split("\n")]
    if hidden:
        lines.append(f"{pad}… +{hidden} more (--limit)")
    return lines


def _list_item(item: Any, cap: int | None, depth: int) -> str:
    if _is_inline(item):
        return f"- {_inline(item)}"
    if isinstance(item, dict) and all(_is_inline(v) for v in item.values() if not _is_empty(v)):
        return "- " + " ".join(f"{k}={_inline(v)}" for k, v in item.items() if not _is_empty(v))
    nested = _lines(item, cap, depth + 1)
    return "-\n" + "\n".join(nested)


register_formatter("auto", lambda data, ctx: render(data, fields=ctx.fields, limit=ctx.limit))
