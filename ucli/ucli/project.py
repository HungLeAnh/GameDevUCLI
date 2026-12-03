"""Unity project discovery: project root, data path, project hash, and the MCP for Unity status files."""
from __future__ import annotations

import hashlib
import json
import os
import re
from dataclasses import dataclass
from pathlib import Path
from typing import Any


@dataclass(frozen=True)
class BridgeStatus:
    port: int
    reloading: bool
    reason: str
    unity_version: str
    heartbeat: str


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


def status_dir() -> Path:
    override = os.environ.get("UNITY_MCP_STATUS_DIR")
    return Path(override) if override else Path.home() / ".unity-mcp"


def read_status(hash: str) -> BridgeStatus | None:
    """None when the file is missing, all-NUL, invalid JSON or has no port. Never raises on bad content."""
    payload = _read_json_file(status_dir() / f"unity-mcp-status-{hash}.json")
    port = _as_port(payload.get("unity_port") if payload else None)
    if port is None:
        return None
    return BridgeStatus(
        port=port,
        reloading=bool(payload.get("reloading", False)),
        reason=str(payload.get("reason") or ""),
        unity_version=str(payload.get("unity_version") or ""),
        heartbeat=str(payload.get("last_heartbeat") or ""),
    )


def read_port_file(hash: str) -> int | None:
    payload = _read_json_file(status_dir() / f"unity-mcp-port-{hash}.json")
    return _as_port(payload.get("unity_port") if payload else None)


def _read_json_file(path: Path) -> dict[str, Any] | None:
    try:
        text = path.read_bytes().decode("utf-8-sig", errors="replace").replace("\x00", "").strip()
        payload = json.loads(text)
    except (OSError, ValueError):
        return None
    return payload if isinstance(payload, dict) else None


def _as_port(value: Any) -> int | None:
    return value if isinstance(value, int) and not isinstance(value, bool) and 0 < value < 65536 else None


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
