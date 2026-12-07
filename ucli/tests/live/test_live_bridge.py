"""ucli's own Editor bridge, against the real Editor of the project ucli is invoked from. Opt in with UCLI_LIVE=1.

`status` is compared with the golden captured from the same project (`UCLI_GOLDEN_PROJECT`, default `atlantis`)
on the MCP path: the text line and the `--json` document, every token and leaf exactly except those the rule table
(`goldens/volatile.toml`) gives a rule, which must then satisfy it (the port: one in the own bridge's range).

The JSON comparison needs the Editor in the golden state (`golden_state.py`): the golden scene active (it is
created for the test and removed afterwards; nothing else in the project changes), Edit mode, the Editor not the
focused application. Until the own bridge serves scene commands, that state is set up through a ucli checkout that
still drives the Editor over MCP for Unity: `UCLI_SETUP_UCLI_PATH=<Dev checkout>/ucli`.
"""
from __future__ import annotations

import json
import os
import re
import socket
import time
import tomllib
from pathlib import Path

import pytest

from ucli import cli
from ucli.discovery import discovery_path, pid_alive, read_discovery
from ucli.project import data_path, find_project_root, project_hash
from tests.live.golden_state import Ucli, enter_golden_scene, leave_golden_scene
from tests.live.json_compare import RunWindow, compare, load_rules
from tests.live.text_compare import compare_text, text_rules

pytestmark = [
    pytest.mark.live,
    pytest.mark.skipif(os.environ.get("UCLI_LIVE") != "1", reason="set UCLI_LIVE=1 with a Unity Editor open"),
]

GOLDENS = Path(__file__).parent / "goldens"
TOKEN_REJECTED = "bad or missing bridge token"
IO_TIMEOUT = 5.0


def golden_project() -> Path:
    return GOLDENS / os.environ.get("UCLI_GOLDEN_PROJECT", "atlantis")


def rule_table() -> dict:
    return tomllib.loads((GOLDENS / "volatile.toml").read_text(encoding="utf-8"))


def rules_of(command: str) -> dict[str, str]:
    return load_rules(rule_table(), command)


def project_root() -> Path:
    root = find_project_root(Path.cwd())
    assert root is not None, "run the live tests from inside the Unity project"
    return root


@pytest.fixture(scope="module")
def golden_scene():
    """The golden state for the JSON comparison, set up through a ucli that can still load scenes."""
    setup_path = os.environ.get("UCLI_SETUP_UCLI_PATH")
    if not setup_path:
        pytest.fail("set UCLI_SETUP_UCLI_PATH to a ucli checkout on the MCP for Unity path (Dev) so the test can put "
                    "the Editor in the golden state")
    ucli = Ucli(project_root(), Path(setup_path))
    original = enter_golden_scene(ucli)
    yield
    leave_golden_scene(ucli, original)


def status_json(capsys) -> tuple[dict, RunWindow]:
    since = time.time_ns() // 1_000_000
    assert cli.main(["status", "--json"]) == 0
    until = time.time_ns() // 1_000_000
    return json.loads(capsys.readouterr().out), RunWindow(since, until)


@pytest.fixture
def discovery():
    root = project_root()
    found = read_discovery(project_hash(data_path(root)))
    assert found is not None, f"no live discovery file under {discovery_path(project_hash(data_path(root))).parent}"
    return found


def lan_address() -> str | None:
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as probe:
        try:
            probe.connect(("10.255.255.255", 1))  # no packet is sent: this only picks the outgoing interface
            address = probe.getsockname()[0]
        except OSError:
            return None
    return None if address.startswith("127.") else address


def framed_exchange(port: int, payload: str, *, expect_close: bool = False) -> tuple[str, dict, bool]:
    """(greeting, reply, whether the bridge then closed the connection) for one request on a fresh connection."""
    with socket.create_connection(("127.0.0.1", port), timeout=IO_TIMEOUT) as connection:
        reader = connection.makefile("rb")
        greeting = reader.readline().decode("ascii").strip()
        body = payload.encode("utf-8")
        connection.sendall(len(body).to_bytes(8, "big") + body)
        length = int.from_bytes(reader.read(8), "big")
        reply = json.loads(reader.read(length).decode("utf-8"))
        closed = expect_close and reader.read(1) == b""
    return greeting, reply, closed


def test_status_prints_the_golden_line_with_the_bridge_port(capsys):
    golden = (golden_project() / "status" / "status.txt").read_text(encoding="utf-8")
    since = time.time_ns() // 1_000_000

    assert cli.main(["status"]) == 0

    window = RunWindow(since, time.time_ns() // 1_000_000)
    assert compare_text(golden, capsys.readouterr().out, text_rules(rule_table(), "status"), window) == []


def test_status_json_matches_the_golden_field_for_field(golden_scene, capsys):
    golden = json.loads((golden_project() / "status" / "status.json").read_text(encoding="utf-8"))

    first, first_window = status_json(capsys)
    second, second_window = status_json(capsys)

    assert compare(golden, first, rules_of("status"), first_window) == []
    assert compare(golden, second, rules_of("status"), second_window, earlier=first) == []


def test_the_discovery_file_names_this_editors_port_pid_and_token(discovery):
    assert 6500 <= discovery.port <= 6599
    assert pid_alive(discovery.pid)
    assert re.fullmatch(r"[0-9a-f]{32}", discovery.token)


def test_a_connect_to_the_lan_address_is_refused(discovery):
    address = lan_address()
    if address is None:
        pytest.skip("this machine has no LAN IPv4 address")

    with pytest.raises(OSError):
        socket.create_connection((address, discovery.port), timeout=IO_TIMEOUT).close()


def test_a_wrong_token_is_refused_and_the_connection_closed(discovery):
    request = json.dumps({"type": "status", "params": {}, "token": "f" * 32})

    greeting, reply, closed = framed_exchange(discovery.port, request, expect_close=True)

    assert greeting == "WELCOME UCLI-BRIDGE 1"
    assert reply == {"status": "error", "error": TOKEN_REJECTED}
    assert closed


def test_a_ping_without_a_token_answers_pong_only(discovery):
    _, reply, _ = framed_exchange(discovery.port, "ping")

    assert reply == {"status": "success", "result": {"message": "pong"}}
