from dataclasses import dataclass
from pathlib import Path

import pytest

from tests.fakes import FakeBridge
from ucli import project


@pytest.fixture(autouse=True)
def status_dir(tmp_path, monkeypatch):
    """Isolated stand-in for ~/.unity-mcp, picked up through UNITY_MCP_STATUS_DIR. Autouse: no test writes to the real one."""
    directory = tmp_path / "unity-mcp"
    directory.mkdir()
    monkeypatch.setenv("UNITY_MCP_STATUS_DIR", str(directory))
    return directory


@pytest.fixture(autouse=True)
def state_home(tmp_path, monkeypatch):
    """Isolated ~/.ucli (UCLI_HOME). Autouse: no test writes to the real one."""
    home = tmp_path / "ucli-state"
    monkeypatch.setenv("UCLI_HOME", str(home))
    return home


@pytest.fixture(autouse=True)
def fast_polling(monkeypatch):
    """Reload polling runs at 10 ms instead of 250 ms in unit tests."""
    import ucli.bridge
    monkeypatch.setattr(ucli.bridge, "POLL_INTERVAL", 0.01)


@pytest.fixture(autouse=True)
def fresh_bridge_sessions():
    """connect_bridge caches one client per project per process; never leak it between tests."""
    import ucli.bridge
    ucli.bridge.close_all_sessions()
    yield
    ucli.bridge.close_all_sessions()


@dataclass
class FakeProject:
    root: Path
    bridge: FakeBridge
    hash: str


@pytest.fixture
def temp_home(tmp_path, monkeypatch):
    """Isolated user home: Path.home() (HOME on POSIX, USERPROFILE on Windows) points into tmp_path."""
    home = tmp_path / "home"
    home.mkdir()
    monkeypatch.setenv("HOME", str(home))
    monkeypatch.setenv("USERPROFILE", str(home))
    return home


@pytest.fixture
def fake_project(tmp_path, status_dir, state_home, monkeypatch):
    """A Unity-project-shaped temp folder plus a FakeBridge registered under its project hash.

    cwd is moved inside the project so `ucli` finds it the way it would in real use.
    """
    root = (tmp_path / "Game").resolve()
    (root / "Assets" / "Scripts").mkdir(parents=True)
    (root / "ProjectSettings").mkdir()
    monkeypatch.chdir(root / "Assets" / "Scripts")
    for name in ("UCLI_PROJECT", "UCLI_TARGET"):
        monkeypatch.delenv(name, raising=False)
    project_hash = project.project_hash(project.data_path(root))
    with FakeBridge(status_dir=status_dir, project_hash=project_hash) as bridge:
        yield FakeProject(root=root, bridge=bridge, hash=project_hash)


@pytest.fixture(autouse=True)
def no_real_adb(monkeypatch):
    """No test may start the real adb; tests that need it install their own fake over this."""
    import ucli.adb

    def refuse(args, serial=None, timeout=0):
        raise AssertionError(f"a test ran the real adb: {args}")
    monkeypatch.setattr(ucli.adb, "run", refuse)
