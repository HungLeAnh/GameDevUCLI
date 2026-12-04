"""Field-for-field comparison of a command's `--json` output against its golden.

Paths are rooted at `data` (the `--json` document is the reply's `data`): `data.items[0].name`. A volatile path
exempts a leaf's *value* only; its presence and JSON type are still checked. `[*]` in a volatile path matches any
list index (`data.items[*].instanceID`).
"""
from __future__ import annotations

import re
from typing import Any

ROOT = "data"


def compare(expected: Any, actual: Any, volatile_paths: list[str] | tuple[str, ...] = ()) -> list[str]:
    """One line per difference: `path: expected <e>, got <a>`. Empty when the documents match."""
    patterns = [_pattern_of(path) for path in volatile_paths]
    differences: list[str] = []
    _compare(ROOT, expected, actual, patterns, differences)
    return differences


def leaf_differences(first: Any, second: Any) -> list[str]:
    """Paths whose values differ between two runs of the same command (the volatile candidates)."""
    return [line.split(":", 1)[0] for line in compare(first, second)]


def _compare(path: str, expected: Any, actual: Any, patterns: list[re.Pattern], out: list[str]) -> None:
    if _type_name(expected) != _type_name(actual):
        out.append(f"{path}: expected {_type_name(expected)} {_short(expected)}, got {_type_name(actual)} {_short(actual)}")
        return
    if isinstance(expected, dict):
        _compare_objects(path, expected, actual, patterns, out)
    elif isinstance(expected, list):
        _compare_lists(path, expected, actual, patterns, out)
    elif expected != actual and not _is_volatile(path, patterns):
        out.append(f"{path}: expected {_short(expected)}, got {_short(actual)}")


def _compare_objects(path: str, expected: dict, actual: dict, patterns: list[re.Pattern], out: list[str]) -> None:
    if list(expected) != list(actual) and set(expected) == set(actual):
        out.append(f"{path}: key order differs: expected {list(expected)}, got {list(actual)}")
    for key in expected:
        if key not in actual:
            out.append(f"{path}.{key}: missing")
        else:
            _compare(f"{path}.{key}", expected[key], actual[key], patterns, out)
    for key in actual:
        if key not in expected:
            out.append(f"{path}.{key}: unexpected key")


def _compare_lists(path: str, expected: list, actual: list, patterns: list[re.Pattern], out: list[str]) -> None:
    if len(expected) != len(actual):
        out.append(f"{path}: expected {len(expected)} items, got {len(actual)}")
    for index, (left, right) in enumerate(zip(expected, actual)):
        _compare(f"{path}[{index}]", left, right, patterns, out)


def _type_name(value: Any) -> str:
    if value is None:
        return "null"
    if isinstance(value, bool):
        return "bool"
    if isinstance(value, int):
        return "int"
    if isinstance(value, float):
        return "float"
    if isinstance(value, str):
        return "string"
    if isinstance(value, list):
        return "list"
    return "object"


def _pattern_of(volatile_path: str) -> re.Pattern:
    escaped = re.escape(volatile_path)
    return re.compile("^" + escaped.replace(re.escape("[*]"), r"\[\d+\]") + "$")


def _is_volatile(path: str, patterns: list[re.Pattern]) -> bool:
    return any(pattern.match(path) for pattern in patterns)


def _short(value: Any, limit: int = 60) -> str:
    text = repr(value)
    return text if len(text) <= limit else text[:limit - 3] + "..."
