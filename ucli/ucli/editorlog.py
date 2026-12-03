"""The Unity Editor log (`%LOCALAPPDATA%/Unity/Editor/Editor.log`): tail, "what is new since last time" through a
byte-offset cursor, and the error filter. Reading is byte-based so a cursor stays valid while the file grows."""
from __future__ import annotations

import os
import re
from pathlib import Path

from . import state

TAIL_BLOCK_BYTES = 1 << 16
ERROR_PATTERN = re.compile(r"error CS\d+|Exception|^Error|Failed")


def default_log_path() -> Path:
    base = os.environ.get("LOCALAPPDATA")
    return (Path(base) if base else Path.home() / "AppData" / "Local") / "Unity" / "Editor" / "Editor.log"


def read_tail(path: Path, lines: int) -> list[str]:
    """The last `lines` complete lines of the file; empty when it is missing."""
    try:
        with open(path, "rb") as handle:
            handle.seek(0, os.SEEK_END)
            position = handle.tell()
            data = b""
            while position > 0 and data.count(b"\n") <= lines:
                step = min(TAIL_BLOCK_BYTES, position)
                position -= step
                handle.seek(position)
                data = handle.read(step) + data
    except OSError:
        return []
    return _decode_lines(data)[-lines:] if lines > 0 else []


def read_from(path: Path, offset: int) -> tuple[list[str], int]:
    """Complete lines written after byte `offset`, and the offset to continue from. A file shorter than
    `offset` was replaced (Unity rotates it on start): reading restarts at the beginning. A final line
    without its newline is left for the next call."""
    try:
        with open(path, "rb") as handle:
            size = handle.seek(0, os.SEEK_END)
            start = 0 if size < offset else offset
            handle.seek(start)
            data = handle.read()
    except OSError:
        return [], offset
    complete = data[:data.rfind(b"\n") + 1]
    return _decode_lines(complete), start + len(complete)


def read_new(path: Path, cursor_name: str, first_read_lines: int = 0) -> list[str]:
    """Lines added since the previous call under `cursor_name` (the cursor lives in ucli's state folder).
    Without a cursor nothing is replayed except the last `first_read_lines` lines; the cursor is set to the end."""
    saved = state.load_json(cursor_name, None)
    if not isinstance(saved, int):
        tail = read_tail(path, first_read_lines)
        state.save_json(cursor_name, file_size(path))
        return tail
    lines, offset = read_from(path, saved)
    state.save_json(cursor_name, offset)
    return lines


def file_size(path: Path) -> int:
    try:
        return os.path.getsize(path)
    except OSError:
        return 0


def filter_errors(lines: list[str]) -> list[str]:
    """Lines matching ERROR_PATTERN, each followed by the one line after it (the usual source location or detail)."""
    keep: set[int] = set()
    for index, line in enumerate(lines):
        if ERROR_PATTERN.search(line):
            keep.update((index, index + 1))
    return [line for index, line in enumerate(lines) if index in keep]


def _decode_lines(data: bytes) -> list[str]:
    return data.decode("utf-8", errors="replace").splitlines()
