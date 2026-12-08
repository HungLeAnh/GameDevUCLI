"""bench/compare.py: the latency table and the goldens hand-off (the Editor-facing parts run in the live suite)."""
import importlib.util
import sys
from pathlib import Path

import pytest

BENCH = Path(__file__).resolve().parents[1] / "bench" / "compare.py"


@pytest.fixture(scope="module")
def compare():
    spec = importlib.util.spec_from_file_location("bench_compare", BENCH)
    module = importlib.util.module_from_spec(spec)
    sys.modules["bench_compare"] = module  # @dataclass looks its module up here
    spec.loader.exec_module(module)
    return module


def test_the_markdown_table_has_one_row_per_scenario_and_marks_a_skipped_one(compare):
    rows = [compare.Row("status", 98.4, 120.0, 0), compare.Row("ui in Play mode", note="skipped: not playing")]
    lines = compare.render_markdown(rows).splitlines()
    assert lines[0] == "| scenario | median ms | worst ms | note |"
    assert lines[2] == "| status | 98 | 120 | exit 0 |"
    assert lines[3] == "| ui in Play mode | - | - | skipped: not playing |"


def test_the_benchmark_has_no_raw_json_comparison_left(compare):
    text = BENCH.read_text(encoding="utf-8")
    for removed in ("raw_chars", "get_editor_state", "manage_scene", "execute_code"):
        assert removed not in text


def test_goldens_need_a_setup_checkout(compare, capsys):
    with pytest.raises(SystemExit):
        compare.main(["--goldens", "atlantis"])
    assert "--setup-ucli-path" in capsys.readouterr().err


def test_goldens_hand_off_to_compare_goldens_and_return_its_exit_code(compare, tmp_path, monkeypatch):
    (tmp_path / "Assets").mkdir()
    (tmp_path / "ProjectSettings").mkdir()
    seen = {}

    class Done:
        returncode = 1

    monkeypatch.setattr(compare.subprocess, "run", lambda command, **kw: seen.update(command=command) or Done())
    code = compare.main(["--project", str(tmp_path), "--goldens", "atlantis", "--setup-ucli-path", "X/ucli",
                         "--groups", "anim"])
    assert code == 1
    assert seen["command"][1].endswith("compare_goldens.py")
    assert seen["command"][seen["command"].index("--groups") + 1] == "anim"
