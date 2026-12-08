"""Compact formatters for the Editor groups. Pure functions: data in, text out (no I/O).

Registered under the names the specs refer to: tree, go_list, console, test_summary,
compile_errors, editor_state. Signature of every formatter: fn(data, ctx) -> str.
"""
from __future__ import annotations

import re
from typing import Any

from .context import Context
from .output import INDENT, fmt_scalar, limit_lines, register_formatter

COMPILE_ERROR_LINES = 20
BORING_COMPONENTS = {"Transform", "RectTransform"}
_UNITY_MESSAGE = re.compile(
    r"^(?P<file>.+?)\((?P<line>\d+),\d+\): (?P<kind>error|warning) (?P<code>CS\d+): (?P<text>.*)$")
_TYPE_TAGS = {"error": "E", "exception": "E", "assert": "E", "warning": "W", "log": "L"}


# ---- editor_state --------------------------------------------------------------------------

def editor_state_line(state: dict, port: int | None = None) -> str:
    """`ready 2022.3.62f3 [port=N] play=yes compiling=no`; busy while compiling or importing."""
    is_compiling = bool(dig(state, "compilation", "is_compiling")
                        or dig(state, "compilation", "is_domain_reload_pending"))
    is_busy = is_compiling or bool(dig(state, "assets", "is_updating"))
    parts = ["busy" if is_busy else "ready", dig(state, "unity", "unity_version") or "?"]
    if port is not None:
        parts.append(f"port={port}")
    parts.append(f"play={_yes_no(bool(dig(state, 'editor', 'play_mode', 'is_playing')))}")
    parts.append(f"compiling={_yes_no(is_compiling)}")
    return " ".join(parts)


def editor_state(data: Any, ctx: Context) -> str:
    scene = dig(data, "editor", "active_scene", "name")
    line = editor_state_line(data if isinstance(data, dict) else {})
    return f"{line} scene={scene}" if scene else line


# ---- tree ----------------------------------------------------------------------------------

def tree(data: Any, ctx: Context) -> str:
    """Nodes `{name, components, active, children, more}` as an indented hierarchy:
    `name [Comp1,Comp2] (inactive)`. A node's `more` counts children left out of the listing."""
    lines: list[str] = []
    for node in data or []:
        _append_tree_lines(node, 0, lines)
    return "\n".join(limit_lines(lines, ctx.limit))


def _append_tree_lines(node: dict, depth: int, lines: list[str]) -> None:
    lines.append(INDENT * depth + _tree_label(node))
    for child in node.get("children") or []:
        _append_tree_lines(child, depth + 1, lines)
    if node.get("more"):
        lines.append(f"{INDENT * (depth + 1)}… +{node['more']} more")


def _tree_label(node: dict) -> str:
    label = node.get("name", "?")
    components = _interesting_components(node.get("components"))
    if components:
        label += f" [{components}]"
    if node.get("active") is False:
        label += " (inactive)"
    return label


# ---- go_list -------------------------------------------------------------------------------

def go_list(data: Any, ctx: Context) -> str:
    """get_gameobject payloads as `/path [comps] active|inactive`, one per line."""
    return "\n".join(limit_lines([_go_line(go) for go in data or []], ctx.limit))


def _go_line(go: dict) -> str:
    parts = [f"/{go.get('path') or go.get('name', '?')}"]
    components = _interesting_components(go.get("componentTypes"))
    if components:
        parts.append(f"[{components}]")
    parts.append("active" if go.get("activeInHierarchy", go.get("active", True)) else "inactive")
    return " ".join(parts)


def _interesting_components(names: list[str] | None) -> str:
    return ",".join(name for name in names or [] if name not in BORING_COMPONENTS)


# ---- console -------------------------------------------------------------------------------

def console(data: Any, ctx: Context) -> str:
    """Console entries deduplicated by (type, message): `E message ×count  file:line` (first location)."""
    groups: dict[tuple[str, str], dict] = {}
    for entry in data or []:
        item = _normalize_entry(entry)
        key = (item["tag"], item["message"])
        if key in groups:
            groups[key]["count"] += 1
        else:
            groups[key] = {**item, "count": 1}
    return "\n".join(limit_lines([_console_line(group) for group in groups.values()], ctx.limit))


def _normalize_entry(entry: Any) -> dict:
    if isinstance(entry, str):
        return {"tag": "L", "message": _first_line(entry), "location": ""}
    message = _first_line(entry.get("message", ""))
    location = f"{entry['file']}:{entry.get('line', 0)}" if entry.get("file") else ""
    return {"tag": _TYPE_TAGS.get(str(entry.get("type", "")).lower(), "L"), "message": message, "location": location}


def _console_line(group: dict) -> str:
    text = f"{group['tag']} {group['message']}"
    if group["count"] > 1:
        text += f" ×{group['count']}"
    return f"{text}  {group['location']}" if group["location"] else text


# ---- item_list -----------------------------------------------------------------------------

def item_list(data: Any, ctx: Context) -> str:
    """`{total, items:[line]}` from the list-returning ucli tools; notes how many were cut off by the tool limit."""
    items = list(data.get("items") or [])
    if not items:
        return "none"
    hidden = int(data.get("total", len(items))) - len(items)
    if hidden > 0:
        items.append(f"… +{hidden} more (--limit)")
    return "\n".join(limit_lines(items, ctx.limit))


# ---- compile_errors ------------------------------------------------------------------------

def compile_errors(data: Any, ctx: Context) -> str:
    """Console entries holding `error CSxxxx` lines -> `compiled ok`, or `N errors` + up to 20
    `file:line CSxxxx message` lines (deduplicated: Unity repeats errors once per assembly)."""
    errors = unique_compile_errors(data)
    if not errors:
        return "compiled ok"
    noun = "error" if len(errors) == 1 else "errors"
    lines = [f"{len(errors)} {noun}"] + [_compile_error_line(e) for e in errors[:COMPILE_ERROR_LINES]]
    if len(errors) > COMPILE_ERROR_LINES:
        lines.append(f"… +{len(errors) - COMPILE_ERROR_LINES} more")
    return "\n".join(lines)


def unique_compile_errors(entries: Any) -> list[dict]:
    """Compile errors parsed out of console entries, first occurrence order, duplicates dropped."""
    seen: set[tuple] = set()
    errors: list[dict] = []
    for entry in entries or []:
        parsed = parse_compile_error(entry)
        if parsed is None:
            continue
        key = (parsed["file"], parsed["line"], parsed["code"], parsed["text"])
        if key not in seen:
            seen.add(key)
            errors.append(parsed)
    return errors


def parse_compile_error(entry: Any) -> dict | None:
    message = entry if isinstance(entry, str) else entry.get("message", "")
    for line in message.splitlines():
        match = _UNITY_MESSAGE.match(line.strip())
        if match and match["kind"] == "error":
            return {"file": match["file"].replace("\\", "/"), "line": int(match["line"]),
                    "code": match["code"], "text": match["text"]}
    return None


def _compile_error_line(error: dict) -> str:
    return f"{error['file']}:{error['line']} {error['code']} {error['text']}"


# ---- test_summary --------------------------------------------------------------------------

def test_summary(data: Any, ctx: Context) -> str:
    """test.job payload -> `G: P pass / F fail / S skip (t s)` + one line per failing test.
    `G` is data['label'] when the caller set one, else the run's mode. Inconclusive tests (counted apart from skips
    by the Test Runner, so absent from `summary.skipped`) are counted from `results[]` and shown only when there are any.
    A job that finished with failing assertions is `failed` without an `error`, and carries no `result`;
    its counts and failures come from `progress` (see _summary_from_progress)."""
    if data.get("status") == "failed":
        if data.get("error"):
            return f"error: test job {data.get('job_id', '?')} failed: {data['error']}"
        return _summary_from_progress(data)
    result = data.get("result") or {}
    summary = result.get("summary") or {}
    leaves = result.get("results") or []
    inconclusive = sum(1 for test in leaves if _state_of(test) == "inconclusive")
    head = (f"{_summary_label(data)}: {summary.get('passed', 0)} pass / {summary.get('failed', 0)} fail / "
            f"{summary.get('skipped', 0)} skip{f' / {inconclusive} inconclusive' if inconclusive else ''} "
            f"({fmt_scalar(round(summary.get('durationSeconds', 0), 1))}s)")
    failures = [_failure_line(test) for test in leaves if _is_failed(test)]
    return "\n".join([head] + failures)


def is_failed_run(data: dict) -> bool:
    """A job the Editor ended as `failed` with no error text: the tests ran and some assertions failed."""
    return data.get("status") == "failed" and not data.get("error")


def _summary_from_progress(data: dict) -> str:
    """Counts the Editor package leaves in `progress` for a failed run: tests completed, the failures it recorded
    (`failures_so_far`, capped; `failures_capped` says it was) and the job's start/finish times. Skips are not reported."""
    progress = data.get("progress") or {}
    failures = progress.get("failures_so_far") or []
    completed = progress.get("completed") or 0
    capped = bool(progress.get("failures_capped"))
    counts = (f"{len(failures)}+ fail / {completed} run" if capped
              else f"{max(completed - len(failures), 0)} pass / {len(failures)} fail")
    head = f"{_summary_label(data)}: {counts} ({fmt_scalar(round(_job_seconds(data), 1))}s)"
    return "\n".join([head] + [_failure_line(failure) for failure in failures])


def _job_seconds(data: dict) -> float:
    started, finished = data.get("started_unix_ms"), data.get("finished_unix_ms")
    return (finished - started) / 1000 if isinstance(started, int) and isinstance(finished, int) else 0.0


def _summary_label(data: dict) -> str:
    return data.get("label") or data.get("mode") or "tests"


def _state_of(test: dict) -> str:
    """The Test Runner's result state without its qualifier: `Failed:Error` -> `failed`, `Skipped:Ignored` -> `skipped`."""
    return str(test.get("state", "")).split(":")[0].strip().lower()


def _is_failed(test: dict) -> bool:
    return _state_of(test) not in ("passed", "skipped", "inconclusive", "ignored")


def _failure_line(test: dict) -> str:
    name = test.get("fullName") or test.get("full_name") or test.get("name", "?")
    return f"FAIL {name}: {_first_line(test.get('message') or '')}".rstrip(": ")


# ---- shared --------------------------------------------------------------------------------

def _first_line(text: str) -> str:
    stripped = text.strip()
    return stripped.splitlines()[0].strip() if stripped else ""


def reflect_value(data: Any, ctx: Context) -> str:
    value = data.get("value") if isinstance(data, dict) else data
    return "(empty)" if value == "" else str(value)


def reflect_text(data: Any, ctx: Context) -> str:
    return str(data.get("text", "")) if isinstance(data, dict) else str(data)


def reflect_find(data: Any, ctx: Context) -> str:
    items = list(data.get("items") or [])
    hidden = int(data.get("total", len(items))) - len(items)
    if hidden > 0:
        items.append(f"… +{hidden} more (--limit)")
    return "\n".join(items) if items else "no matches"


def dig(data: Any, *path: str) -> Any:
    for part in path:
        data = data.get(part) if isinstance(data, dict) else None
    return data


def _yes_no(flag: bool) -> str:
    return "yes" if flag else "no"


for _name, _fn in (("editor_state", editor_state), ("tree", tree), ("go_list", go_list), ("console", console), ("item_list", item_list),
                   ("compile_errors", compile_errors), ("test_summary", test_summary),
                   ("reflect_value", reflect_value), ("reflect_text", reflect_text), ("reflect_find", reflect_find)):
    register_formatter(_name, _fn)
