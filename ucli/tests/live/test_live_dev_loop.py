"""Slice 4 live: the dev loop over ucli's own bridge (exec, refresh, test). Opt in with UCLI_LIVE=1.

Run from inside the Unity project whose Editor is open, with com.gamedev.ucli pointing at this checkout and listed in
`testables` (the package's own EditMode tests and the explicit probes in unity/Tests/Probes/TestRunProbes.cs are run).
The byte-for-byte output of `exec`, `refresh` and `test list` / `test run` is checked against the goldens by
tools/compare_goldens.py; this file checks the behaviour around them: compile errors (exit 6), failing tests (exit 5),
resuming a job, and a test run that spans a domain reload.

`test_refresh_wait_reports_compile_errors_with_exit_6` writes a broken script into `Assets/__ucli_live/` for a moment
(and removes it, compiling again, before it ends).
"""
from __future__ import annotations

import json
import os
import re
import shutil
import threading
import time
from pathlib import Path

import pytest

from ucli import cli
from ucli.discovery import discovery_path
from ucli.project import data_path, find_project_root, project_hash

pytestmark = [
    pytest.mark.live,
    pytest.mark.skipif(os.environ.get("UCLI_LIVE") != "1", reason="set UCLI_LIVE=1 with a Unity Editor open"),
]

RELOAD_PROBE = "Ucli.Tests.TestRunProbes.ARunSpanningADomainReloadFinishes"
FAILING_PROBE = "Ucli.Tests.TestRunProbes.AFailingTest"
SUMMARY = re.compile(r"^(?P<label>\S+): (?P<passed>\d+) pass / (?P<failed>\d+) fail / (?P<skipped>\d+) skip \([0-9.]+s\)$")
SCRATCH = "Assets/__ucli_live"


def run(capsys, *argv) -> tuple[int, str]:
    code = cli.main(list(argv))
    captured = capsys.readouterr()
    return code, (captured.out + captured.err).strip()


def project_root() -> Path:
    root = find_project_root(Path.cwd())
    assert root is not None, "run the live tests from inside the Unity project"
    return root


def raw_discovery() -> dict:
    return json.loads(discovery_path(project_hash(data_path(project_root()))).read_text(encoding="utf-8"))


# ---- exec ---------------------------------------------------------------------------------------------------------

def test_exec_prints_the_returned_value(capsys):
    assert run(capsys, "exec", "6 * 7") == (0, "42")


def test_exec_json_answers_the_value_and_the_compiler(capsys):
    code, out = run(capsys, "--json", "exec", "return 6 * 7;")
    assert (code, json.loads(out)) == (0, {"result": 42, "compiler": "codedom"})


def test_exec_with_a_compile_error_prints_the_compiler_lines_and_exits_1(capsys):
    assert run(capsys, "exec", "return foo bar;") == (1, "error: Compilation failed\nL1: Unexpected symbol `bar'")


def test_exec_refuses_a_blocked_pattern_unless_unsafe(capsys):
    code, out = run(capsys, "exec", 'return "File.Delete";')
    assert code == 1 and out.startswith("error: Blocked pattern detected: Code contains blocked pattern: 'File.Delete'.")
    assert run(capsys, "exec", "--unsafe", 'return "File.Delete";') == (0, "File.Delete")


# ---- refresh --------------------------------------------------------------------------------------------------------

def test_refresh_wait_prints_compiled_ok_after_a_clean_compile(capsys):
    assert run(capsys, "--timeout", "300", "refresh", "--compile", "request", "--wait") == (0, "compiled ok")


@pytest.fixture
def broken_script():
    folder = project_root() / SCRATCH
    folder.mkdir(exist_ok=True)
    script = folder / "UcliLiveBroken.cs"
    script.write_text("public class UcliLiveBroken { void M() { int x = ; } }\n", encoding="utf-8")
    try:
        yield script
    finally:
        shutil.rmtree(folder, ignore_errors=True)
        folder.with_name(folder.name + ".meta").unlink(missing_ok=True)
        assert cli.main(["--timeout", "300", "refresh", "--wait"]) == 0, "the project compiles again"


def test_refresh_wait_reports_compile_errors_with_exit_6(capsys, broken_script):
    code, out = run(capsys, "--timeout", "300", "refresh", "--wait")
    lines = out.splitlines()
    assert code == 6
    assert re.match(r"^\d+ errors?$", lines[0])
    assert any(line.startswith(f"{SCRATCH}/UcliLiveBroken.cs:1 CS") for line in lines[1:]), out


# ---- test -----------------------------------------------------------------------------------------------------------

def test_test_run_of_the_packages_own_tests_prints_the_summary_and_exits_0(capsys):
    code, out = run(capsys, "--timeout", "600", "test", "run", "--mode", "EditMode", "--filter", "ExecSafetyTests")
    match = SUMMARY.match(out.splitlines()[0])
    assert code == 0 and match, out
    assert match["label"] == "EditMode" and int(match["passed"]) > 10 and match["failed"] == "0"


def test_test_run_exits_5_and_names_the_failing_test(capsys):
    code, out = run(capsys, "--timeout", "600", "test", "run", "--filter", FAILING_PROBE)
    assert code == 5, out
    assert f"FAIL {FAILING_PROBE}" in out


def test_test_list_pages_the_editors_tests(capsys):
    code, out = run(capsys, "--json", "test", "list", "--mode", "EditMode", "--filter", "ExecSafetyTests", "--page-size", "3")
    data = json.loads(out)
    assert code == 0
    assert list(data) == ["items", "cursor", "nextCursor", "totalCount", "pageSize", "hasMore"]
    assert (data["cursor"], data["nextCursor"], data["pageSize"], data["hasMore"]) == (0, 3, 3, True)
    assert all(item["full_name"].startswith("Ucli.Tests.ExecSafetyTests.") for item in data["items"])


def test_test_job_resumes_a_run_that_timed_out(capsys):
    code, out = run(capsys, "--timeout", "0.5", "test", "run", "--filter", "ExecOpsTests")
    resume = re.search(r"resume with: ucli test job ([0-9a-f]{32})", out)
    assert code == 4 and resume, out
    code, out = run(capsys, "--timeout", "600", "test", "job", resume[1])
    assert code == 0 and SUMMARY.match(out.splitlines()[0]), out


class BridgeRestarts(threading.Thread):
    """Records each new `started_at` of the discovery file (a domain reload restarts the bridge)."""

    def __init__(self):
        super().__init__(daemon=True)
        self.seen: list[str] = []
        self.stopping = threading.Event()

    def run(self) -> None:
        while not self.stopping.is_set():
            try:
                started = raw_discovery()["started_at"]
            except (OSError, ValueError, KeyError):
                started = None
            if started and (not self.seen or self.seen[-1] != started):
                self.seen.append(started)
            time.sleep(0.05)


def test_a_test_run_that_spans_a_domain_reload_still_reports_its_final_result(capsys):
    watcher = BridgeRestarts()
    watcher.start()
    try:
        code, out = run(capsys, "--timeout", "600", "test", "run", "--filter", RELOAD_PROBE)
    finally:
        watcher.stopping.set()
        watcher.join()
    assert len(watcher.seen) >= 2, "the probe reloaded the domain (the bridge restarted) during the run"
    assert code == 0, out
    assert out.splitlines()[0].startswith("EditMode: 1 pass / 0 fail / 0 skip")
