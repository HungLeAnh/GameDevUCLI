"""Stored UI scans (`snap`) and the line normalization `diff` compares them by. Files live in
`~/.ucli/snaps/<project hash>/<name>.txt`: a `# <here line>` header, then the `ui` text."""
from __future__ import annotations

import os
import re
from pathlib import Path

from . import state
from .context import usage_error

DEFAULT_NAME = "last"
HEADER_PREFIX = "# "

_NAME = re.compile(r"[A-Za-z0-9_.-]+")
_ID = re.compile(r"^#\d+ ")
_COORDINATES = re.compile(r" \(-?\d+,-?\d+\)(?=$| off| blocked by)")


def validate_name(name: str) -> str:
    if not _NAME.fullmatch(name) or name.startswith("."):
        raise usage_error(f"invalid snap name '{name}': use letters, digits, '_', '-' and '.'")
    return name


def save(project_hash: str, name: str, text: str) -> Path:
    path = _path(project_hash, name)
    path.parent.mkdir(parents=True, exist_ok=True)
    temp = path.with_name(path.name + ".tmp")
    temp.write_text(text, encoding="utf-8")
    os.replace(temp, path)
    return path


def load(project_hash: str, name: str) -> str | None:
    try:
        return _path(project_hash, name).read_text(encoding="utf-8")
    except OSError:
        return None


def normalize(text: str, exact: bool) -> list[str]:
    """The comparable lines of a stored or fresh scan. Unless `exact`, `#id` prefixes and `(x,y)` coordinates
    are dropped: they shift whenever anything above an element appears or moves. Header comments never count."""
    lines = [line for line in text.splitlines() if not line.startswith(HEADER_PREFIX)]
    if exact:
        return lines
    return [_COORDINATES.sub("", _ID.sub("", line)) for line in lines]


def _path(project_hash: str, name: str) -> Path:
    return state.state_dir() / "snaps" / project_hash / f"{validate_name(name)}.txt"
