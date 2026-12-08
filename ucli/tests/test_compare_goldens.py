"""compare_goldens must never pass when it compared nothing, and must say which commands --prelude exempted."""
import sys
from pathlib import Path

import pytest

PACKAGE_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PACKAGE_ROOT / "tools"))
import compare_goldens as cg  # noqa: E402


class Boom(AssertionError):
    """Raised by the fakes so a test notices the Editor being driven."""


@pytest.fixture
def no_editor(monkeypatch):
    def touch(*args, **kwargs):
        raise Boom("the Editor must not be touched when nothing would be compared")

    monkeypatch.setattr(cg.CompareRunner, "run_pass", touch)
    monkeypatch.setattr(cg.repo_guard, "snapshot", touch)


def run(tmp_path, *extra):
    return cg.main(["--project", str(tmp_path), "--name", "atlantis", "--setup-ucli-path", str(tmp_path), *extra])


def test_a_filter_that_matches_no_command_exits_non_zero(no_editor, tmp_path, capsys):
    assert run(tmp_path, "--ids", "no.such-command") == 1
    assert "nothing would be compared" in capsys.readouterr().out


def test_a_group_filter_that_matches_nothing_exits_non_zero(no_editor, tmp_path):
    assert run(tmp_path, "--groups", "nosuchgroup") == 1


def test_a_prelude_that_exempts_every_selected_command_exits_non_zero_and_names_them(no_editor, tmp_path, capsys):
    assert run(tmp_path, "--ids", "test.list", "--prelude", "test.list") == 1
    assert "test.list" in capsys.readouterr().out


def test_the_commands_a_prelude_exempts_are_listed_and_the_rest_still_compared(tmp_path, monkeypatch, capsys):
    class Capture:
        pass

    seen = {}

    def fake_run_pass(self, commands, with_setup):
        seen["keys"] = [command.key for command in commands]
        return {command.golden_stem: Capture() for command in commands}

    monkeypatch.setattr(cg.CompareRunner, "run_pass", fake_run_pass)
    monkeypatch.setattr(cg.repo_guard, "snapshot", lambda project: {})
    monkeypatch.setattr(cg.repo_guard, "assert_unchanged", lambda before, project: None)
    monkeypatch.setattr(cg.editor_hygiene, "ui_toolkit_present", lambda project: True)
    monkeypatch.setattr(cg.editor_hygiene, "remove_ui_toolkit_if_new", lambda *a: None)
    monkeypatch.setattr(cg, "differences", lambda *a, **k: [])

    code = run(tmp_path, "--ids", "test.list", "--prelude", "test.run")

    assert code == 0
    assert sorted(seen["keys"]) == ["test.list", "test.run"]
    out = capsys.readouterr().out
    assert "NOT COMPARED (--prelude, run only): test.run" in out
    assert "1/1 match" in out
