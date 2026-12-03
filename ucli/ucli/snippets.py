"""Saved C# bodies for `exec`. Project snippets (<root>/.ucli/snippets) shadow user snippets (~/.ucli/snippets)."""
from __future__ import annotations

import json
import re
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Literal

from .context import UcliError, usage_error
from .state import state_dir

Scope = Literal["project", "user"]
EXTENSION = ".cs"
_VALID_NAME = re.compile(r"^[A-Za-z0-9][A-Za-z0-9_-]*$")
_PLACEHOLDER = re.compile(r"\{\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*\}\}")


@dataclass
class Snippet:
    name: str
    scope: Scope
    path: Path


def list_snippets(root: Path | None) -> list[Snippet]:
    """Every visible snippet by name; a project snippet hides the user snippet it shadows."""
    found: dict[str, Snippet] = {}
    for scope in _scopes_by_priority(root):
        for path in sorted(_folder(scope, root).glob(f"*{EXTENSION}")):
            found.setdefault(path.stem, Snippet(path.stem, scope, path))
    return [found[name] for name in sorted(found)]


def load(name: str, root: Path | None) -> str:
    for snippet in list_snippets(root):
        if snippet.name == name:
            return snippet.path.read_text(encoding="utf-8-sig")
    raise UcliError(f"no snippet '{name}' (see: ucli snip ls)")


def save(name: str, body: str, scope: Scope, root: Path | None) -> Path:
    _require_valid_name(name)
    if scope == "project" and root is None:
        raise usage_error("not inside a Unity project: save with --user, or pass --project")
    folder = _folder(scope, root)
    folder.mkdir(parents=True, exist_ok=True)
    path = folder / f"{name}{EXTENSION}"
    path.write_text(body, encoding="utf-8")
    return path


def remove(name: str, root: Path | None) -> Scope:
    """Deletes the snippet that would run (the project copy when both exist); returns the scope it was in."""
    for snippet in list_snippets(root):
        if snippet.name == name:
            snippet.path.unlink()
            return snippet.scope
    raise UcliError(f"no snippet '{name}' (see: ucli snip ls)")


def render(body: str, variables: dict[str, Any]) -> str:
    """Replaces `{{name}}` with the variable's value (JSON text for non-strings). Missing variables are an error."""
    missing = sorted({name for name in _PLACEHOLDER.findall(body) if name not in variables})
    if missing:
        raise usage_error(f"snippet needs: {', '.join(missing)} (pass them as name=value)")
    return _PLACEHOLDER.sub(lambda match: _as_text(variables[match.group(1)]), body)


def _as_text(value: Any) -> str:
    return value if isinstance(value, str) else json.dumps(value)


def _scopes_by_priority(root: Path | None) -> list[Scope]:
    return ["project", "user"] if root is not None else ["user"]


def _folder(scope: Scope, root: Path | None) -> Path:
    return root / ".ucli" / "snippets" if scope == "project" else state_dir() / "snippets"


def _require_valid_name(name: str) -> None:
    if not _VALID_NAME.match(name):
        raise usage_error(f"snippet name '{name}' must be letters, digits, '-' or '_'")
