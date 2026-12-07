from pathlib import Path

import pytest

from tests.live import repo_guard
from ucli.project import find_project_root


@pytest.fixture(autouse=True)
def state_home(monkeypatch):
    """Live tests read the real discovery and agent port files: undo the root conftest's isolated ~/.ucli."""
    monkeypatch.delenv("UCLI_HOME", raising=False)


@pytest.fixture(scope="session", autouse=True)
def game_repo_unchanged():
    """A live session must leave the game repo as it found it: `git status` and the content of every file it lists
    (a saved scene would show here). Fails the session loudly at the end otherwise."""
    root = find_project_root(Path.cwd())
    before = repo_guard.snapshot(root) if root is not None else None
    yield
    if root is not None:
        repo_guard.assert_unchanged(before, root)
