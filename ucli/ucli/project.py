"""Unity project discovery: project root, data path, project hash, Android package id."""
from __future__ import annotations

import hashlib
import re
from pathlib import Path


def find_project_root(start: Path) -> Path | None:
    """The nearest ancestor (or `start` itself) holding both Assets/ and ProjectSettings/."""
    start = Path(start).resolve()
    for folder in (start, *start.parents):
        if (folder / "Assets").is_dir() and (folder / "ProjectSettings").is_dir():
            return folder
    return None


def data_path(root: Path) -> str:
    """What Unity's Application.dataPath returns: forward slashes, drive letter as on disk."""
    return Path(root).resolve().as_posix() + "/Assets"


def project_hash(data_path: str) -> str:
    return hashlib.sha1(data_path.encode("utf-8")).hexdigest()[:8]


def android_package(root: Path) -> str | None:
    """Android `applicationIdentifier` from ProjectSettings/ProjectSettings.asset (a YAML block of
    `<platform>: <id>` lines); None when the file or the entry is missing."""
    try:
        lines = (Path(root) / "ProjectSettings" / "ProjectSettings.asset").read_text(encoding="utf-8-sig").splitlines()
    except OSError:
        return None
    block = iter(lines)
    for line in block:
        if line.strip() == "applicationIdentifier:":
            return _android_entry(block)
    return None


def _android_entry(block_lines) -> str | None:
    for line in block_lines:
        match = re.match(r"^\s{4}(\w+):\s*(\S+)\s*$", line)
        if match is None:
            return None  # the block ended without an Android entry
        if match.group(1) == "Android":
            return match.group(2)
    return None
