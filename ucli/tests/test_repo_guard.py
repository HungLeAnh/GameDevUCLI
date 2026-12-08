"""The game-repo guard: a live or golden run must leave the project's `git status` and every touched file as it found them.

Slice 4's live runs re-serialised the consumer project's own scene (`test.run` saved the dirty scene). The guard takes a
snapshot of `git status --porcelain` plus a content hash of every listed file before a run and fails loudly when the
snapshot differs afterwards. A file that was already modified and is saved again keeps its ` M` status line, so the hash
is what catches it.
"""
import subprocess
from pathlib import Path

import pytest

from tests.live import repo_guard


def git(repo: Path, *args: str) -> None:
    subprocess.run(["git", "-C", str(repo), "-c", "user.name=t", "-c", "user.email=t@t", *args], check=True,
                   capture_output=True)


@pytest.fixture
def repo(tmp_path):
    root = tmp_path / "game"
    (root / "Project" / "Assets").mkdir(parents=True)
    git(root, "init", "-q")
    (root / "Project" / "Assets" / "Scene.unity").write_text("one\n", encoding="utf-8")
    (root / "Project" / "Assets" / "Other.asset").write_text("other\n", encoding="utf-8")
    git(root, "add", "-A")
    git(root, "commit", "-q", "-m", "init")
    return root


def test_an_untouched_repo_passes(repo):
    before = repo_guard.snapshot(repo / "Project")
    repo_guard.assert_unchanged(before, repo / "Project")


def test_a_new_file_is_reported(repo):
    before = repo_guard.snapshot(repo / "Project")
    (repo / "Project" / "Assets" / "New.asset").write_text("x", encoding="utf-8")
    with pytest.raises(repo_guard.RepoChanged, match=r"Assets/New.asset"):
        repo_guard.assert_unchanged(before, repo / "Project")


def test_a_modified_file_is_reported(repo):
    before = repo_guard.snapshot(repo / "Project")
    (repo / "Project" / "Assets" / "Scene.unity").write_text("two\n", encoding="utf-8")
    with pytest.raises(repo_guard.RepoChanged, match=r"Scene.unity"):
        repo_guard.assert_unchanged(before, repo / "Project")


def test_a_file_that_was_already_modified_and_is_saved_again_is_reported(repo):
    scene = repo / "Project" / "Assets" / "Scene.unity"
    scene.write_text("developer edit\n", encoding="utf-8")
    before = repo_guard.snapshot(repo / "Project")
    scene.write_text("saved by a tool\n", encoding="utf-8")
    with pytest.raises(repo_guard.RepoChanged, match=r"Scene.unity"):
        repo_guard.assert_unchanged(before, repo / "Project")


def test_a_file_that_was_already_modified_and_is_left_alone_passes(repo):
    (repo / "Project" / "Assets" / "Scene.unity").write_text("developer edit\n", encoding="utf-8")
    before = repo_guard.snapshot(repo / "Project")
    repo_guard.assert_unchanged(before, repo / "Project")


def test_a_deleted_file_is_reported(repo):
    before = repo_guard.snapshot(repo / "Project")
    (repo / "Project" / "Assets" / "Other.asset").unlink()
    with pytest.raises(repo_guard.RepoChanged, match=r"Other.asset"):
        repo_guard.assert_unchanged(before, repo / "Project")


def test_a_file_with_a_space_and_brackets_in_its_name_is_tracked(repo):
    odd = repo / "Project" / "Assets" / "stacktrace (13).log.meta"
    odd.write_text("a", encoding="utf-8")
    before = repo_guard.snapshot(repo / "Project")
    odd.write_text("b", encoding="utf-8")
    with pytest.raises(repo_guard.RepoChanged, match=r"stacktrace \(13\)"):
        repo_guard.assert_unchanged(before, repo / "Project")


def test_the_guarded_block_fails_when_the_body_saves_a_file(repo):
    with pytest.raises(repo_guard.RepoChanged):
        with repo_guard.guarded(repo / "Project"):
            (repo / "Project" / "Assets" / "Scene.unity").write_text("saved\n", encoding="utf-8")


def test_the_guarded_block_does_not_hide_the_bodys_own_exception(repo):
    with pytest.raises(ValueError):
        with repo_guard.guarded(repo / "Project"):
            (repo / "Project" / "Assets" / "Scene.unity").write_text("saved\n", encoding="utf-8")
            raise ValueError("body failed")


def test_a_folder_that_is_not_in_a_git_repo_fails_loudly(tmp_path):
    with pytest.raises(repo_guard.GitUnavailable, match=r"not .*git|git .*failed"):
        repo_guard.snapshot(tmp_path)


def test_a_missing_git_executable_fails_loudly(repo, monkeypatch):
    def no_git(*args, **kwargs):
        raise FileNotFoundError("git")

    monkeypatch.setattr(repo_guard.subprocess, "run", no_git)
    with pytest.raises(repo_guard.GitUnavailable, match="git"):
        repo_guard.snapshot(repo / "Project")


def test_a_failing_git_status_fails_loudly(repo, monkeypatch):
    real = subprocess.run

    def fails_on_status(command, *args, **kwargs):
        if "status" in command:
            return subprocess.CompletedProcess(command, 128, b"", b"fatal: broken index")
        return real(command, *args, **kwargs)

    monkeypatch.setattr(repo_guard.subprocess, "run", fails_on_status)
    with pytest.raises(repo_guard.GitUnavailable, match="broken index"):
        repo_guard.snapshot(repo / "Project")


def ignored_settings(repo: Path) -> Path:
    (repo / ".gitignore").write_text("UserSettings/\n", encoding="utf-8")
    git(repo, "add", "-A")
    git(repo, "commit", "-q", "-m", "ignore")
    for folder in ("UserSettings", "ProjectSettings"):
        (repo / "Project" / folder).mkdir(exist_ok=True)
    (repo / "Project" / "UserSettings" / "EditorUserSettings.asset").write_text("a\n", encoding="utf-8")
    return repo / "Project" / "UserSettings" / "EditorUserSettings.asset"


def test_an_ignored_user_settings_file_that_changes_is_reported(repo):
    ignored = ignored_settings(repo)
    before = repo_guard.snapshot(repo / "Project")
    ignored.write_text("b\n", encoding="utf-8")
    with pytest.raises(repo_guard.RepoChanged, match=r"EditorUserSettings.asset"):
        repo_guard.assert_unchanged(before, repo / "Project")


def test_an_ignored_project_settings_file_that_appears_is_reported(repo):
    (repo / ".gitignore").write_text("Project/ProjectSettings/Generated.asset\n", encoding="utf-8")
    git(repo, "add", "-A")
    git(repo, "commit", "-q", "-m", "ignore")
    (repo / "Project" / "ProjectSettings").mkdir()
    before = repo_guard.snapshot(repo / "Project")
    (repo / "Project" / "ProjectSettings" / "Generated.asset").write_text("x", encoding="utf-8")
    with pytest.raises(repo_guard.RepoChanged, match=r"Generated.asset"):
        repo_guard.assert_unchanged(before, repo / "Project")


def test_editor_window_layouts_are_not_counted(repo):
    ignored_settings(repo)
    layouts = repo / "Project" / "UserSettings" / "Layouts"
    layouts.mkdir()
    before = repo_guard.snapshot(repo / "Project")
    (layouts / "CurrentMaximizeLayout.dwlt").write_text("moved window", encoding="utf-8")
    repo_guard.assert_unchanged(before, repo / "Project")
