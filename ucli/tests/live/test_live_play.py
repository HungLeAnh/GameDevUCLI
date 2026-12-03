"""Slice 6 live checks against the real Editor of the project ucli is invoked from. Opt in with UCLI_LIVE=1.

Read-only on the game: enters Play mode, reads `here` / `ui` / `get`, leaves Play mode. Nothing is clicked or set
in the real game (a click can change save data); click / wait-ui / set are exercised on a throwaway scene by hand.
Never run in parallel with other live calls.
"""
import json
import os
import socket
import time

import pytest

from ucli import cli, project, state
from ucli.project import find_project_root

pytestmark = [
    pytest.mark.live,
    pytest.mark.skipif(os.environ.get("UCLI_LIVE") != "1", reason="set UCLI_LIVE=1 with a Unity Editor open"),
]

AGENT_START_SECONDS = 180
AGENT_STOP_SECONDS = 60


def run(capsys, *argv):
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


def port_file():
    root = find_project_root(os.getcwd())
    return state.state_dir() / f"agent-{project.project_hash(project.data_path(root))}.json"


def wait_for(condition, seconds):
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        if condition():
            return True
        time.sleep(1)
    return False


def port_is_free(port):
    probe = socket.socket()
    try:
        probe.bind(("127.0.0.1", port))
        return True
    except OSError:
        return False
    finally:
        probe.close()


def enter_play(capsys):
    run(capsys, "editor", "play")
    assert wait_for(port_file().exists, AGENT_START_SECONDS), "the agent never wrote its port file"
    return json.loads(port_file().read_text(encoding="utf-8"))["port"]


def leave_play(capsys, port):
    run(capsys, "editor", "stop")  # the bridge may drop this connection while Play mode ends
    assert wait_for(lambda: not port_file().exists(), AGENT_STOP_SECONDS), "the port file outlived Play mode"
    assert wait_for(lambda: port_is_free(port), AGENT_STOP_SECONDS), f"port {port} is still taken"


def test_three_play_mode_cycles_leave_no_listener_and_no_port_file(capsys):
    for _ in range(3):
        port = enter_play(capsys)
        assert 7777 <= port <= 7799
        code, out = run(capsys, "--timeout", "30", "here")
        assert code == 0 and out.startswith("scene="), out
        leave_play(capsys, port)


def test_here_ui_and_get_answer_from_the_running_game(capsys):
    port = enter_play(capsys)
    try:
        code, out = run(capsys, "--timeout", "30", "here")
        assert code == 0 and " t=" in out and " fps=" in out and " ts=" in out
        code, out = run(capsys, "--timeout", "30", "ui")
        assert code == 0 and out.strip()
        code, out = run(capsys, "get", "T:UnityEngine.Application.isPlaying")
        assert (code, out) == (0, "true\n")
        code, out = run(capsys, "get", "A:Assets")
        assert not out.startswith("error: A: is Editor only")
    finally:
        leave_play(capsys, port)
    code, out = run(capsys, "here")
    assert code == 0 and out.startswith("edit scene=")
