"""Runs against the real Editor of the project ucli is invoked from. Opt in with UCLI_LIVE=1.

Never run in parallel: every new bridge connection kicks the other connected clients.
Read-only calls only.
"""
import os
import re
import subprocess
import sys
import time

import pytest

from ucli import cli

pytestmark = [
    pytest.mark.live,
    pytest.mark.skipif(os.environ.get("UCLI_LIVE") != "1", reason="set UCLI_LIVE=1 with a Unity Editor open"),
]

STATUS_LINE = re.compile(r"^(ready|busy) \S+ port=\d+ play=(yes|no) compiling=(yes|no)$")


def test_status_prints_one_line_for_the_open_editor(capsys):
    assert cli.main(["status"]) == 0
    assert STATUS_LINE.match(capsys.readouterr().out.strip())


def test_call_get_editor_state_returns_unity_version(capsys):
    assert cli.main(["call", "get_editor_state", "--json"]) == 0
    assert '"unity_version"' in capsys.readouterr().out


def test_status_wall_time_is_reported(capsys):
    """Reported, not asserted: the budget is 120 ms on a warm Editor."""
    samples = []
    for _ in range(3):
        started = time.perf_counter()
        subprocess.run([sys.executable, "-m", "ucli.cli", "status"], capture_output=True, check=True)
        samples.append((time.perf_counter() - started) * 1000)
    with capsys.disabled():
        print(f"\nucli status wall time ms: {[round(s) for s in samples]}")
