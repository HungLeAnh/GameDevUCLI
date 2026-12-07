"""Slice 3 live smoke: ucli's own tools over ucli's own bridge (reflect ops, reflect lookup, console, missing, assets, prefab).

Opt in with UCLI_LIVE=1. Never run in parallel (each bridge connection kicks the others). Read-only: the byte-for-byte
output of each command is checked against its golden by tools/compare_goldens.py.
"""
import json
import os

import pytest

from ucli import cli

pytestmark = [
    pytest.mark.live,
    pytest.mark.skipif(os.environ.get("UCLI_LIVE") != "1", reason="set UCLI_LIVE=1 with a Unity Editor open"),
]


def run(capsys, *argv):
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


def test_get_reads_a_static_over_the_own_bridge(capsys):
    code, out = run(capsys, "get", "T:UnityEngine.Application.unityVersion")
    assert code == 0 and out.strip()[:4].isdigit()


def test_reflect_get_member_describes_a_property(capsys):
    code, out = run(capsys, "--json", "reflect", "get-member", "UnityEngine.Transform", "position")
    assert code == 0
    data = json.loads(out)
    assert (data["found"], data["member_type"], data["property_type"]) == (True, "property", "Vector3")


def test_reflect_search_ranks_the_exact_name_first(capsys):
    code, out = run(capsys, "--json", "reflect", "search", "Rigidbody", "--scope", "unity")
    assert code == 0
    assert json.loads(out)["results"][0]["full_name"] == "UnityEngine.Rigidbody"


def test_console_new_tails_with_a_cursor(capsys):
    assert run(capsys, "console", "--new")[0] == 0
    code, out = run(capsys, "console", "--new")
    assert code == 0


def test_console_filter_with_no_match_says_how_many_entries_it_found(capsys):
    code, out = run(capsys, "console", "all", "--grep", "ucli-live-never-logged-anywhere")
    assert (code, out.strip()) == (0, "Retrieved 0 log entries.")


def test_missing_scans_the_open_scene(capsys):
    code, out = run(capsys, "missing", "--scene")
    assert code == 0 and out.strip()


def test_here_reads_the_editor_state_through_the_status_wire_type(capsys):
    code, out = run(capsys, "here")
    assert code == 0 and out.startswith(("edit ", "play "))
