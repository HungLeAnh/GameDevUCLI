"""Guard for the game repo a live or golden run works in: it must come out exactly as it went in.

`snapshot(project)` records `git status --porcelain` (every untracked file listed individually) and a content hash of
each listed file; `assert_unchanged(before, project)` raises `RepoChanged` naming every file whose status or content is
different now. The hash matters: a file the developer had already modified keeps the same ` M` line when a tool saves
it again (Slice 4's runs re-serialised the consumer project's own scene this way).

Ignored files are invisible to `git status`, but Unity keeps real state in some of them: the snapshot also hashes every
ignored file it can see under `UserSettings/` and `ProjectSettings/` (status `!!`), except `UserSettings/Layouts/` and
`UserSettings/Search/`, which hold Editor window layout and search-index state that the Editor rewrites on its own.

When git is missing, or fails (including "not a git repository"), `snapshot` raises `GitUnavailable`: a guard that
cannot look must not pass silently.

Our tooling may only write under `Assets/__ucli_golden` and `Assets/__ucli_live`, and removes them afterwards, so a clean
run leaves no trace. Use `guarded(project)` around a run, or the snapshot pair where the run is spread over a fixture.
"""
from __future__ import annotations

import hashlib
import subprocess
from contextlib import contextmanager
from pathlib import Path
from typing import Iterator

MISSING = "<missing>"
FOLDER = "<folder>"
IGNORED = "!!"
WATCHED_IGNORED = ("UserSettings", "ProjectSettings")
EDITOR_OWNED = ("UserSettings/Layouts/", "UserSettings/Search/")


class RepoChanged(AssertionError):
    """The game repo is not as the run found it."""


class GitUnavailable(RuntimeError):
    """git is missing, or a git command failed: the guard cannot tell whether the repo changed."""


def snapshot(project: Path) -> dict[str, str]:
    """`{path: "<status> <content hash>"}` for every path `git status` lists plus the watched ignored files.

    Raises `GitUnavailable` when git is missing or any git command fails (that includes a folder outside a git repo)."""
    root = Path(_git(project, "rev-parse", "--show-toplevel").strip())
    prefix = _git(project, "rev-parse", "--show-prefix").strip()  # the project's folder inside the repo ("" at its root)
    listing = _git(project, "status", "--porcelain=v1", "-z", "--untracked-files=all")
    found = {path: f"{status} {_content_hash(root / path)}" for status, path in _entries(listing)}
    ignored = _git(project, "ls-files", "-z", "--others", "--ignored", "--exclude-standard", "--full-name",
                   "--", *WATCHED_IGNORED)
    for path in filter(None, ignored.split("\0")):
        if not path.startswith(tuple(prefix + owned for owned in EDITOR_OWNED)) and path not in found:
            found[path] = f"{IGNORED} {_content_hash(root / path)}"
    return found


def assert_unchanged(before: dict[str, str], project: Path) -> None:
    """Raises `RepoChanged` listing each path whose status or content differs from `before`."""
    after = snapshot(project)
    lines = []
    for path in sorted(set(before) | set(after)):
        if before.get(path) != after.get(path):
            lines.append(f"  {path}: was {_describe(before.get(path))}, now {_describe(after.get(path))}")
    if lines:
        raise RepoChanged("the run changed the game repo (git status / file content differs from before it):\n"
                          + "\n".join(lines))


@contextmanager
def guarded(project: Path) -> Iterator[None]:
    """Snapshot, run the block, and fail loudly when the repo differs; the block's own exception is never hidden."""
    before = snapshot(project)
    try:
        yield
    except BaseException:
        try:
            assert_unchanged(before, project)
        except RepoChanged as changed:
            print(f"WARNING: {changed}")
        raise
    assert_unchanged(before, project)


def _describe(entry: str | None) -> str:
    return "clean" if entry is None else entry


def _git(project: Path, *args: str) -> str:
    try:
        done = subprocess.run(["git", "-C", str(project), *args], capture_output=True, check=False)
    except OSError as error:
        raise GitUnavailable(f"git could not be run ({error}); the repo guard cannot check {project}") from error
    if done.returncode != 0:
        detail = done.stderr.decode("utf-8", errors="replace").strip() or f"exit {done.returncode}"
        raise GitUnavailable(f"`git {' '.join(args)}` failed in {project}: {detail}")
    return done.stdout.decode("utf-8", errors="replace")


def _entries(listing: str) -> Iterator[tuple[str, str]]:
    """Porcelain v1 `-z` records: `XY path` and, for a rename or copy, the old path as one more record."""
    records = [record for record in listing.split("\0") if record]
    index = 0
    while index < len(records):
        record = records[index]
        status, path = record[:2], record[3:]
        yield status, path
        index += 2 if status[0] in "RC" or status[1] in "RC" else 1


def _content_hash(path: Path) -> str:
    if path.is_dir():
        return FOLDER
    try:
        return hashlib.sha1(path.read_bytes()).hexdigest()
    except OSError:
        return MISSING
