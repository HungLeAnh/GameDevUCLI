import json
import os
import time

import pytest

from tests.fakes import dead_pid
from ucli import discovery


def write_discovery(state_home, hash_="abcd1234", **overrides) -> None:
    payload = {"port": 6501, "pid": os.getpid(), "token": "f" * 32, "reloading": False,
               "unity_version": "2022.3.62f3", "project_path": "D:/Game", "started_at": "2026-12-04T09:00:00Z"}
    payload.update(overrides)
    state_home.mkdir(parents=True, exist_ok=True)
    (state_home / f"bridge-{hash_}.json").write_text(json.dumps(payload), encoding="utf-8")


def test_the_discovery_file_lives_in_ucli_home(state_home):
    assert discovery.discovery_path("abcd1234") == state_home / "bridge-abcd1234.json"


def test_a_live_editors_discovery_file_is_read(state_home):
    write_discovery(state_home)
    found = discovery.read_discovery("abcd1234")
    assert found == discovery.BridgeDiscovery(port=6501, pid=os.getpid(), token="f" * 32, reloading=False,
                                              unity_version="2022.3.62f3", project_path="D:/Game")


def test_a_reloading_discovery_file_tells_when_the_reload_was_marked(state_home):
    write_discovery(state_home, reloading=True)
    marked_at = time.time() - 42
    os.utime(discovery.discovery_path("abcd1234"), (marked_at, marked_at))
    found = discovery.read_discovery("abcd1234")
    assert found.reloading is True
    assert found.reloading_since == pytest.approx(marked_at, abs=1)


def test_a_discovery_file_that_is_not_reloading_has_no_reload_time(state_home):
    write_discovery(state_home)
    assert discovery.read_discovery("abcd1234").reloading_since is None


def test_a_missing_discovery_file_reads_as_none(state_home):
    assert discovery.read_discovery("abcd1234") is None


def test_a_discovery_file_whose_editor_is_gone_is_deleted_and_ignored(state_home):
    write_discovery(state_home, pid=dead_pid())
    assert discovery.read_discovery("abcd1234") is None
    assert not discovery.discovery_path("abcd1234").exists()


@pytest.mark.parametrize("content", ["{not json", "[]", '{"port": "6501", "pid": 1, "token": "t"}',
                                     '{"port": 6501, "pid": 1}', '{"port": 70000, "pid": 1, "token": "t"}',
                                     '{"port": 6501, "pid": true, "token": "t"}'])
def test_a_malformed_discovery_file_reads_as_none(state_home, content):
    state_home.mkdir(parents=True, exist_ok=True)
    discovery.discovery_path("abcd1234").write_text(content, encoding="utf-8")
    assert discovery.read_discovery("abcd1234") is None


def test_the_disabled_marker_of_a_live_editor_says_disabled(state_home):
    state_home.mkdir(parents=True, exist_ok=True)
    discovery.disabled_marker_path("abcd1234").write_text(json.dumps({"pid": os.getpid()}), encoding="utf-8")
    assert discovery.is_disabled("abcd1234") is True


def test_the_disabled_marker_of_a_dead_editor_is_deleted_and_ignored(state_home):
    state_home.mkdir(parents=True, exist_ok=True)
    marker = discovery.disabled_marker_path("abcd1234")
    marker.write_text(json.dumps({"pid": dead_pid()}), encoding="utf-8")
    assert discovery.is_disabled("abcd1234") is False
    assert not marker.exists()


def test_no_disabled_marker_is_not_disabled(state_home):
    assert discovery.is_disabled("abcd1234") is False


def test_pid_alive_tells_a_running_process_from_an_exited_one():
    assert discovery.pid_alive(os.getpid()) is True
    assert discovery.pid_alive(dead_pid()) is False


@pytest.mark.skipif(os.name != "nt", reason="os.kill(pid, 0) terminates the process on Windows")
def test_pid_alive_never_calls_os_kill_on_windows(monkeypatch):
    def forbidden(*args):
        raise AssertionError("os.kill on Windows terminates the process")
    monkeypatch.setattr(os, "kill", forbidden)
    assert discovery.pid_alive(os.getpid()) is True


def test_on_posix_a_discovery_file_others_can_read_gets_one_warning(state_home, monkeypatch, capsys):
    write_discovery(state_home)
    monkeypatch.setattr(discovery, "_is_posix", lambda: True)
    monkeypatch.setattr(discovery, "_mode_of", lambda path: 0o644)
    monkeypatch.setattr(discovery, "_warned", set())
    assert discovery.read_discovery("abcd1234") is not None
    discovery.read_discovery("abcd1234")
    err = capsys.readouterr().err
    assert err.count("warning:") == 1
    assert "readable by other users (mode 644)" in err
    assert f"chmod 600 {discovery.discovery_path('abcd1234')}" in err


def test_on_posix_an_owner_only_discovery_file_gets_no_warning(state_home, monkeypatch, capsys):
    write_discovery(state_home)
    monkeypatch.setattr(discovery, "_is_posix", lambda: True)
    monkeypatch.setattr(discovery, "_mode_of", lambda path: 0o600)
    monkeypatch.setattr(discovery, "_warned", set())
    discovery.read_discovery("abcd1234")
    assert capsys.readouterr().err == ""


def test_on_windows_the_mode_is_not_checked(state_home, monkeypatch, capsys):
    write_discovery(state_home)
    monkeypatch.setattr(discovery, "_is_posix", lambda: False)
    monkeypatch.setattr(discovery, "_mode_of", lambda path: 0o666)
    monkeypatch.setattr(discovery, "_warned", set())
    discovery.read_discovery("abcd1234")
    assert capsys.readouterr().err == ""
