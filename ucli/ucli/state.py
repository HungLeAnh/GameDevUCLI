"""Persistent per-user state under ~/.ucli (cursors, snaps, snippets). Override the folder with UCLI_HOME."""
from __future__ import annotations

import json
import os
from pathlib import Path
from typing import Any


def state_dir() -> Path:
    override = os.environ.get("UCLI_HOME")
    return Path(override) if override else Path.home() / ".ucli"


def load_json(name: str, default: Any) -> Any:
    path = state_dir() / f"{name}.json"
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return default


def save_json(name: str, value: Any) -> None:
    """Atomic write: a reader never sees a half-written file."""
    path = state_dir() / f"{name}.json"
    path.parent.mkdir(parents=True, exist_ok=True)
    temp = path.with_name(path.name + ".tmp")
    temp.write_text(json.dumps(value), encoding="utf-8")
    os.replace(temp, path)
