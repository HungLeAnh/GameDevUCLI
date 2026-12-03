"""File-level search that needs no Editor: GUIDs from `.meta` files, and "which files contain this text".
ripgrep does the search when it is installed; a threaded byte scan is the fallback.
`run_rg` is the only place a process is started; tests replace it (a module-level callable)."""
from __future__ import annotations

import fnmatch
import mmap
import os
import re
import shutil
import subprocess
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

from .context import EXIT_FAILED, UcliError

REFERENCE_GLOBS = ["*.unity", "*.prefab", "*.asset", "*.mat", "*.controller", "*.anim", "*.overrideController",
                   "*.playable", "*.spriteatlas", "*.guiskin", "*.mask", "*.lighting", "*.shadergraph", "*.vfx"]
RG_TIMEOUT_SECONDS = 120.0
SCAN_THREADS = 16
SCAN_CHUNK_BYTES = 1 << 20
_GUID_LINE = re.compile(r"^guid:\s*([0-9a-f]{32})\s*$", re.MULTILINE)


def find_guid(meta_path: Path) -> str:
    """The `guid:` of a `.meta` file."""
    try:
        text = Path(meta_path).read_text(encoding="utf-8-sig", errors="replace")
    except OSError as exc:
        raise UcliError(f"cannot read {meta_path}: {exc.strerror or exc}", EXIT_FAILED) from exc
    match = _GUID_LINE.search(text)
    if match is None:
        raise UcliError(f"no guid in {meta_path}", EXIT_FAILED)
    return match.group(1)


def find_rg() -> str | None:
    return shutil.which("rg")


def files_containing(pattern: str, globs: list[str], roots: list[Path], head_bytes: int | None = None) -> list[str]:
    """Sorted forward-slash paths of the files under `roots` (matching `globs`) that contain `pattern` literally.
    `head_bytes` limits how much of each file the fallback scan reads (for markers that sit at the top)."""
    existing = [Path(root) for root in roots if Path(root).is_dir()]
    if not existing:
        return []
    if find_rg():
        return rg_files(pattern, globs, existing)
    return py_scan(pattern.encode("utf-8"), globs, existing, head_bytes)


def run_rg(args: list[str]) -> subprocess.CompletedProcess:
    try:
        return subprocess.run(["rg", *args], capture_output=True, timeout=RG_TIMEOUT_SECONDS, check=False)
    except subprocess.TimeoutExpired:
        raise UcliError(f"rg timed out after {RG_TIMEOUT_SECONDS:g}s", EXIT_FAILED) from None
    except OSError as exc:
        raise UcliError(f"cannot run rg: {exc}", EXIT_FAILED) from exc


def rg_files(pattern: str, globs: list[str], roots: list[Path]) -> list[str]:
    """`rg -l --fixed-strings`. Exit 1 = nothing found; exit 2 with no output = rg itself failed."""
    args = ["-l", "--fixed-strings", "--no-ignore", "--no-messages"]
    for glob in globs:
        args += ["-g", glob]
    process = run_rg([*args, "-e", pattern, "--", *[str(root) for root in roots]])
    if process.returncode not in (0, 1) and not process.stdout:
        message = process.stderr.decode("utf-8", errors="replace").strip().splitlines()
        raise UcliError(f"rg failed: {message[0] if message else 'exit ' + str(process.returncode)}", EXIT_FAILED)
    lines = process.stdout.decode("utf-8", errors="replace").splitlines()
    return sorted(line.replace("\\", "/") for line in lines if line)


def py_scan(pattern_bytes: bytes, globs: list[str], roots: list[Path], head_bytes: int | None = None) -> list[str]:
    """Same answer as rg_files without rg: walk the roots (skipping hidden and `~` folders, as Unity does),
    read candidate files on a thread pool and keep those whose bytes contain the pattern."""
    candidates = [path for root in roots for path in _walk(Path(root), globs)]
    with ThreadPoolExecutor(max_workers=SCAN_THREADS) as pool:
        flags = pool.map(lambda path: _file_contains(path, pattern_bytes, head_bytes), candidates)
        return sorted(path.as_posix() for path, found in zip(candidates, flags) if found)


def _walk(root: Path, globs: list[str]):
    matches = _glob_matcher(globs)
    for folder, subfolders, names in os.walk(root):
        subfolders[:] = [name for name in subfolders if not name.startswith(".") and not name.endswith("~")]
        for name in names:
            if matches(name):
                yield Path(folder) / name


def _glob_matcher(globs: list[str]):
    """Plain `*.ext` globs (the common case) become one `endswith` check; anything else falls back to fnmatch."""
    if all(glob.startswith("*.") and not any(char in glob[1:] for char in "*?[") for glob in globs):
        suffixes = tuple(glob[1:] for glob in globs)
        return lambda name: name.endswith(suffixes)
    return lambda name: any(fnmatch.fnmatch(name, glob) for glob in globs)


def _file_contains(path: Path, pattern: bytes, head_bytes: int | None) -> bool:
    return _mapped_contains(path, pattern) if head_bytes is None else _head_contains(path, pattern, head_bytes)


def _mapped_contains(path: Path, pattern: bytes) -> bool:
    """Whole-file search through a memory map: no copy of the file, about twice as fast as reading chunks."""
    try:
        with open(path, "rb") as handle:
            if os.fstat(handle.fileno()).st_size == 0:
                return False
            with mmap.mmap(handle.fileno(), 0, access=mmap.ACCESS_READ) as view:
                return view.find(pattern) >= 0
    except (OSError, ValueError):
        return False


def _head_contains(path: Path, pattern: bytes, head_bytes: int) -> bool:
    """Search only the first `head_bytes`, in chunks with an overlap so a match across a boundary is still found."""
    overlap = max(len(pattern) - 1, 0)
    remaining = head_bytes
    tail = b""
    try:
        with open(path, "rb") as handle:
            while remaining > 0:
                chunk = handle.read(min(SCAN_CHUNK_BYTES, remaining))
                if not chunk:
                    return False
                window = tail + chunk
                if pattern in window:
                    return True
                tail = window[len(window) - overlap:] if overlap else b""
                remaining -= len(chunk)
    except OSError:
        return False
    return False
