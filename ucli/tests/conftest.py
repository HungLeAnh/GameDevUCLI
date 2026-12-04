from dataclasses import dataclass
from pathlib import Path

import pytest

from tests.fakes import FakeBridge
from ucli import project


@pytest.fixture(autouse=True)
def state_home(tmp_path, monkeypatch):
    """Isolated ~/.ucli (UCLI_HOME): the bridge's discovery file, the agent's port file, cursors, snaps.
    Autouse: no test reads or writes the real one."""
    home = tmp_path / "ucli-state"
    monkeypatch.setenv("UCLI_HOME", str(home))
    return home


@pytest.fixture(autouse=True)
def fast_polling(monkeypatch):
    """Reload polling runs at 10 ms instead of 250 ms, and "not running" is decided after 0.3 s instead of 5 s.
    The fake bridge has no timeout of its own (the real one answers "timed out" at `timeout_ms`), so the client's
    socket waits exactly `--timeout`, without the margin that lets the real bridge's error arrive first."""
    import ucli.bridge
    monkeypatch.setattr(ucli.bridge, "POLL_INTERVAL", 0.01)
    monkeypatch.setattr(ucli.bridge, "REPLY_MARGIN_SECONDS", 0.0)
    monkeypatch.setattr(ucli.bridge, "NOT_RUNNING_GRACE", 0.3)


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
def fake_project(tmp_path, state_home, monkeypatch):
    """A Unity-project-shaped temp folder plus a FakeBridge announced under its project hash.

    cwd is moved inside the project so `ucli` finds it the way it would in real use.
    """
    root = (tmp_path / "Game").resolve()
    (root / "Assets" / "Scripts").mkdir(parents=True)
    (root / "ProjectSettings").mkdir()
    monkeypatch.chdir(root / "Assets" / "Scripts")
    for name in ("UCLI_PROJECT", "UCLI_TARGET"):
        monkeypatch.delenv(name, raising=False)
    project_hash = project.project_hash(project.data_path(root))
    with FakeBridge(discovery_dir=state_home, project_hash=project_hash) as bridge:
        yield FakeProject(root=root, bridge=bridge, hash=project_hash)


@pytest.fixture(autouse=True)
def no_real_adb(monkeypatch):
    """No test may start the real adb; tests that need it install their own fake over this."""
    import ucli.adb

    def refuse(args, serial=None, timeout=0):
        raise AssertionError(f"a test ran the real adb: {args}")
    monkeypatch.setattr(ucli.adb, "run", refuse)
