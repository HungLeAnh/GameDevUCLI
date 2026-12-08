from pathlib import Path

import pytest

from tests.live import editor_hygiene, repo_guard
from tests.live.golden_state import Ucli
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


@pytest.fixture(autouse=True)
def play_mode_is_stopped_afterwards():
    """Every live test leaves Play mode, whether it passed, failed or was interrupted: the next test (and the
    developer) must find the Editor stopped."""
    yield
    root = find_project_root(Path.cwd())
    if root is not None:
        editor_hygiene.stop_play_mode(Ucli(root, None))


@pytest.fixture(scope="session", autouse=True)
def ui_toolkit_folder_is_not_left_behind():
    """`Assets/UI Toolkit` appears when a run creates a PanelSettings asset; remove it when the session did not find it."""
    root = find_project_root(Path.cwd())
    existed = editor_hygiene.ui_toolkit_present(root) if root is not None else True
    yield
    if root is not None:
        editor_hygiene.remove_ui_toolkit_if_new(Ucli(root, None), root, existed)
