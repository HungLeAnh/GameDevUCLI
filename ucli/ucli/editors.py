"""Installed Unity Editors and the Editor version a project needs. Windows Unity Hub layout:
`<root>/<version>/Editor/Unity.exe`, roots = Hub's default folder plus its `secondaryInstallPath.json`."""
from __future__ import annotations

import json
import os
import re
import shutil
import subprocess
import tempfile
from contextlib import contextmanager
from dataclasses import dataclass
from pathlib import Path

from .context import EXIT_FAILED, EXIT_TIMEOUT, EXIT_UNREACHABLE, UcliError

DEFAULT_HUB_EDITOR_DIR = Path("C:/Program Files/Unity/Hub/Editor")
LOCKFILE = Path("Temp") / "UnityLockfile"
BATCH_MIN_TIMEOUT_SECONDS = 1800.0  # a batch Unity run is minutes long, whatever the default --timeout is
BATCH_BASE_ARGS = ["-batchmode", "-nographics"]
_DETACHED_FLAGS = 0x00000008 | 0x00000200  # DETACHED_PROCESS | CREATE_NEW_PROCESS_GROUP (Windows)
_VERSION_LINE = re.compile(r"^m_EditorVersion:\s*(\S+)", re.MULTILINE)


def hub_editor_roots() -> list[Path]:
    """The folders that hold one `<version>` folder per installed Editor."""
    roots = [DEFAULT_HUB_EDITOR_DIR]
    secondary = _secondary_install_path()
    if secondary is not None:
        roots.append(secondary)
    return roots


def installed_editors() -> dict[str, Path]:
    """Editor version -> its `Editor` folder (the one holding Unity.exe and Data/)."""
    editors: dict[str, Path] = {}
    for root in hub_editor_roots():
        try:
            candidates = sorted(root.iterdir())
        except OSError:
            continue
        for folder in candidates:
            if (folder / "Editor").is_dir():
                editors.setdefault(folder.name, folder / "Editor")
    return editors


def project_editor_version(root: Path) -> str | None:
    """`m_EditorVersion` from ProjectSettings/ProjectVersion.txt; None when the file is missing or unreadable."""
    try:
        text = (Path(root) / "ProjectSettings" / "ProjectVersion.txt").read_text(encoding="utf-8-sig")
    except OSError:
        return None
    match = _VERSION_LINE.search(text)
    return match.group(1) if match else None


def project_editor(root: Path) -> Path | None:
    """The installed Editor folder for the project's version; None when it is not installed."""
    version = project_editor_version(root)
    return installed_editors().get(version) if version else None


@dataclass(frozen=True)
class BatchResult:
    exit_code: int
    log: list[str]  # the batch run's log file, line by line


def editor_exe(version: str) -> Path:
    """Unity.exe of an installed Editor version."""
    editor = installed_editors().get(version)
    if editor is None:
        raise UcliError(f"Unity {version} is not installed (see: ucli editors)", EXIT_FAILED)
    return editor / "Unity.exe"


def project_editor_exe(root: Path) -> Path:
    version = project_editor_version(root)
    if version is None:
        raise UcliError(f"cannot read the Editor version of {root} (ProjectSettings/ProjectVersion.txt)", EXIT_FAILED)
    return editor_exe(version)


def is_project_locked(root: Path) -> bool:
    """True while an Editor holds `Temp/UnityLockfile` (it keeps the file open with sharing denied, so
    opening it for writing fails). A missing lockfile means no Editor has the project open."""
    try:
        with open(Path(root) / LOCKFILE, "r+b"):
            return False
    except FileNotFoundError:
        return False
    except OSError:
        return True


def require_unlocked(root: Path) -> None:
    if is_project_locked(root):
        raise UcliError("the project is open in an Editor (Temp/UnityLockfile is locked); use the bridge commands "
                        "instead (status, test run, build run, exec), or `ucli close` first", EXIT_FAILED)


def start_detached(command: list[str]) -> None:
    """Start a process that outlives ucli. Tests replace this."""
    flags = _DETACHED_FLAGS if os.name == "nt" else 0
    try:
        subprocess.Popen(command, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                         creationflags=flags, close_fds=True)
    except OSError as exc:
        raise UcliError(f"cannot start {command[0]}: {exc}", EXIT_UNREACHABLE) from exc


def run_unity(command: list[str], timeout: float) -> int:
    """Run a Unity batch process to completion and return its exit code. Tests replace this."""
    try:
        return subprocess.run(command, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                              timeout=timeout, check=False).returncode
    except subprocess.TimeoutExpired:
        raise UcliError(f"Unity batch run timed out after {timeout:g}s", EXIT_TIMEOUT) from None
    except OSError as exc:
        raise UcliError(f"cannot start Unity: {exc}", EXIT_UNREACHABLE) from exc


def run_batch(root: Path, args: list[str], timeout: float, quit_when_done: bool = True) -> BatchResult:
    """`Unity -batchmode -nographics [-quit] -projectPath <root> -logFile <temp> <args>`; refuses while an Editor
    has the project open. Returns the exit code and the log, then removes the temp log."""
    require_unlocked(root)
    log_dir = Path(tempfile.mkdtemp(prefix="ucli-batch-"))
    log_path = log_dir / "unity.log"
    command = [str(project_editor_exe(root)), *BATCH_BASE_ARGS, *(["-quit"] if quit_when_done else []),
               "-projectPath", str(root), "-logFile", str(log_path), *args]
    try:
        exit_code = run_unity(command, max(timeout, BATCH_MIN_TIMEOUT_SECONDS))
        return BatchResult(exit_code, _read_log(log_path))
    finally:
        shutil.rmtree(log_dir, ignore_errors=True)


@contextmanager
def temporary_results_file():
    """A path for a test-results XML inside a temp folder that is removed afterwards."""
    with tempfile.TemporaryDirectory(prefix="ucli-tests-") as folder:
        yield Path(folder) / "results.xml"


def open_project(root: Path) -> Path:
    """Launch the project's Editor detached; returns the exe that was started."""
    if is_project_locked(root):
        raise UcliError("the project is already open in an Editor (Temp/UnityLockfile is locked)", EXIT_FAILED)
    exe = project_editor_exe(root)
    start_detached([str(exe), "-projectPath", str(root)])
    return exe


def _read_log(path: Path) -> list[str]:
    try:
        return path.read_text(encoding="utf-8", errors="replace").splitlines()
    except OSError:
        return []


def _secondary_install_path() -> Path | None:
    appdata = os.environ.get("APPDATA")
    if not appdata:
        return None
    try:
        value = json.loads((Path(appdata) / "UnityHub" / "secondaryInstallPath.json").read_text(encoding="utf-8-sig"))
    except (OSError, ValueError):
        return None
    return Path(value) if isinstance(value, str) and value else None
