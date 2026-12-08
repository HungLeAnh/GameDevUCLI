"""The golden capture tool's catalog and pass logic (no Editor: the runner is faked)."""
import json
import sys
from pathlib import Path

import pytest

PACKAGE_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PACKAGE_ROOT / "tools"))
import capture_goldens as cg  # noqa: E402

GOLDEN_PROJECTS = ("atlantis", "dailycooking")


class FakeRunner:
    def __init__(self):
        self.passes: list[list[str]] = []
        self.restarts = 0

    def restart_editor(self):
        self.restarts += 1

    def run_pass(self, commands, with_setup):
        self.passes.append([command.key for command in commands])
        return {command.golden_stem: command.key for command in commands}


def command(id_, **fields):
    return cg.Command(id=id_, argv=id_.split("."), **fields)


# ---- single-pass commands -------------------------------------------------------------------------------------------

def test_a_single_pass_command_runs_in_the_first_pass_only():
    runner = FakeRunner()

    results = cg.run_all(runner, [command("asset.create"), command("asset.info")], 2, False,
                         single_pass={"asset.create"})

    assert runner.passes == [["asset.create", "asset.info"], ["asset.info"]]
    assert list(results[1]) == ["asset/info"]


def test_a_pass_left_with_nothing_to_run_neither_runs_nor_restarts_the_editor():
    runner = FakeRunner()

    cg.run_all(runner, [command("asset.create")], 2, True, single_pass={"asset.create"})

    assert runner.passes == [["asset.create"]]
    assert runner.restarts == 1


def test_the_rule_check_report_explains_single_pass_commands_without_counting_them(tmp_path):
    report = golden_files(tmp_path, "asset/create", "asset/info", "go/find")
    report.write_text("# old header\nasset/create: non-JSON output differs between the passes\n"
                      "go/find: kept from an earlier run\n", encoding="utf-8")

    total = cg.write_rule_check(report, {"asset/info": ["json: data.x: expected 1, got 2"]}, 7,
                                explained={"asset/create": "single pass in atlantis: cannot delete"})

    assert total == 2
    assert report.read_text(encoding="utf-8").splitlines() == [
        "# pass 2 vs pass 1 under volatile.toml (last run 7): 2 problem(s)",
        "# asset/create: not checked: single pass in atlantis: cannot delete",
        "asset/info: json: data.x: expected 1, got 2",
        "go/find: kept from an earlier run"]


def test_the_rule_check_report_drops_lines_of_commands_that_no_longer_have_a_golden(tmp_path):
    report = golden_files(tmp_path, "go/find")
    report.write_text("asset/move: an old failure\ngo/find: kept from an earlier run\n", encoding="utf-8")

    assert cg.write_rule_check(report, {}, 7) == 1
    assert report.read_text(encoding="utf-8").splitlines()[1:] == ["go/find: kept from an earlier run"]


def golden_files(folder: Path, *stems: str) -> Path:
    """A golden project folder holding `stems`; returns its report path."""
    for stem in stems:
        (folder / stem).parent.mkdir(parents=True, exist_ok=True)
        (folder / f"{stem}.txt").write_text("", encoding="utf-8")
    return folder / "_rule_check.txt"


# ---- the shipped catalog --------------------------------------------------------------------------------------------

def shipped_catalog() -> cg.Catalog:
    return cg.load_catalog(cg.DEFAULT_COMMANDS)


def golden_index(project: str) -> dict:
    return json.loads((cg.GOLDENS_DIR / project / "_index.json").read_text(encoding="utf-8"))["commands"]


def test_a_skipped_command_has_no_catalog_entry_and_no_golden():
    catalog = shipped_catalog()

    assert not set(catalog.skipped) & {entry.id for entry in catalog.commands}
    for project in GOLDEN_PROJECTS:
        skipped_here = set(catalog.skipped) | set(catalog.skipped_in.get(project, {}))
        assert not skipped_here & {entry["id"] for entry in golden_index(project).values()}, project


def test_asset_move_has_no_mcp_reference_to_compare_against():
    catalog = shipped_catalog()

    assert "Slice 6" in catalog.skipped["asset.move"]
    for project in GOLDEN_PROJECTS:
        assert "asset/move" not in golden_index(project)
        assert not list((cg.GOLDENS_DIR / project / "asset").glob("move.*"))


def test_every_single_pass_command_is_in_the_catalog_and_explained_in_its_report():
    catalog = shipped_catalog()
    by_key = {entry.key: entry for entry in catalog.commands}
    for project, reasons in catalog.single_pass_in.items():
        report = (cg.GOLDENS_DIR / project / "_rule_check.txt").read_text(encoding="utf-8")
        for key, reason in reasons.items():
            stem = by_key[key].golden_stem
            assert f"# {stem}: not checked: {reason}" in report.splitlines()
            assert not [line for line in report.splitlines() if line.startswith(f"{stem}: ")]


@pytest.mark.parametrize("project", [*GOLDEN_PROJECTS, None])
def test_every_bridge_command_is_captured_or_skipped_with_a_reason(project):
    assert cg.uncovered(shipped_catalog(), project) == []


def test_the_renderer_feature_commands_say_that_no_capture_was_made():
    skipped = shipped_catalog().skipped
    for name in ("add", "configure", "remove", "reorder", "toggle"):
        assert "no capture was made" in skipped[f"gfx.feature-{name}"]
        assert "capture in dailycooking" not in skipped[f"gfx.feature-{name}"]


# ---- the `port` rule's range depends on which bridge produced the output under test ----------------------------------

def _status_rules():
    import tomllib
    return tomllib.loads(cg.DEFAULT_RULES.read_text(encoding="utf-8"))


def _window():
    return cg.RunWindow(0, 1)


def test_a_status_line_from_our_bridge_passes_with_the_own_bridge_port_range():
    from tests.live.json_compare import BRIDGE_PORTS
    golden = "ready 2022.3.62f3 port=6403 play=no compiling=no\n"
    ours = "ready 2022.3.62f3 port=6500 play=no compiling=no\n"

    assert cg.check_text(golden, ours, "status", _status_rules(), _window(), ports=BRIDGE_PORTS) == []


def test_a_status_line_from_our_bridge_fails_the_mcp_range_that_captures_use():
    golden = "ready 2022.3.62f3 port=6403 play=no compiling=no\n"
    ours = "ready 2022.3.62f3 port=6500 play=no compiling=no\n"

    assert cg.check_text(golden, ours, "status", _status_rules(), _window()) != []


def test_the_own_bridge_range_is_not_widened_to_accept_mcp_ports():
    from tests.live.json_compare import BRIDGE_PORTS
    golden = "ready 2022.3.62f3 port=6403 play=no compiling=no\n"
    from_mcp = "ready 2022.3.62f3 port=6403 play=no compiling=no\n"

    assert cg.check_text(golden, from_mcp, "status", _status_rules(), _window(), ports=BRIDGE_PORTS) != []
    assert (BRIDGE_PORTS.start, BRIDGE_PORTS.stop) == (6500, 6600)


def test_the_json_check_takes_the_range_too():
    from tests.live.json_compare import BRIDGE_PORTS
    rules = {"json": {"x": {"data.port": "port"}}}
    golden, ours = '{"port": 6403}', '{"port": 6501}'

    assert cg.check_json(golden, ours, "x", rules, _window(), ports=BRIDGE_PORTS) == []
    assert cg.check_json(golden, ours, "x", rules, _window()) != []
