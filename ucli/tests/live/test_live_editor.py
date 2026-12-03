"""Slice 2 live smoke against the real Editor of the project ucli is invoked from. Opt in with UCLI_LIVE=1.

Never run in parallel (each bridge connection kicks the others). Read-only plus `exec` of a harmless expression.
"""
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


def test_scene_tree_depth_one_lists_the_scene_roots(capsys):
    code, out = run(capsys, "scene", "tree", "--depth", "1")
    assert code == 0
    assert out.strip() and not out.startswith("error:")
    assert not any(line.startswith(" ") for line in out.splitlines())


def test_exec_returns_the_bare_value_of_an_expression(capsys):
    code, out = run(capsys, "exec", "1+1")
    assert (code, out) == (0, "2\n")


def test_exec_reports_compile_errors_as_line_messages(capsys):
    code, out = run(capsys, "exec", "foo bar")
    assert code == 1
    assert out.splitlines()[0] == "error: Compilation failed"
    assert out.splitlines()[1].startswith("L1: ")


def test_console_errors_and_editor_state_answer(capsys):
    assert run(capsys, "console", "errors")[0] == 0
    code, out = run(capsys, "editor", "state")
    assert code == 0 and out.startswith(("ready ", "busy "))


def test_refresh_wait_reports_the_compile_state(capsys):
    code, out = run(capsys, "refresh", "--wait")
    assert code in (0, 6)
    assert out.startswith(("compiled ok", "1 error", "2 errors")) or " errors" in out.splitlines()[0]
