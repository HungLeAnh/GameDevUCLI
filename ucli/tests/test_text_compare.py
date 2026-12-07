"""Text goldens: exact lines, except captured tokens that must satisfy their rule (same rules as JSON)."""
import tomllib
from pathlib import Path

import pytest

from tests.live.json_compare import RunWindow
from tests.live.text_compare import compare_text, text_rules

TABLE = tomllib.loads((Path(__file__).parent / "live" / "goldens" / "volatile.toml").read_text(encoding="utf-8"))
WINDOW = RunWindow(since_ms=1_000_000, until_ms=1_010_000, skew_ms=500)
PORT = {r"port=(\d+)": "port"}
IDS = {r"instanceID=(-?\d+)": "instance_id"}


# ---- exact lines ----------------------------------------------------------------------------------------------------

def test_identical_text_has_no_differences():
    assert compare_text("name: Cube\nactive: true\n", "name: Cube\nactive: true\n") == []


def test_a_changed_line_is_reported_with_its_number():
    assert compare_text("name: Cube\nactive: true", "name: Cube\nactive: false") == [
        "text line 2: expected 'active: true', got 'active: false'"]


def test_a_different_line_count_is_reported():
    assert compare_text("a\nb", "a") == ["text: expected 2 lines, got 1"]


def test_text_around_a_captured_token_is_still_compared_exactly():
    assert compare_text("ready 2022.3 port=6403 play=no", "ready 2022.3 port=6500 play=yes", PORT) == [
        "text line 1: expected 'ready 2022.3 port=<port> play=no', got 'ready 2022.3 port=<port> play=yes'"]


def test_a_token_missing_from_the_output_is_a_line_difference():
    assert compare_text("port=6403", "port=none", PORT) == ["text line 1: expected 'port=<port>', got 'port=none'"]


# ---- port -----------------------------------------------------------------------------------------------------------

def test_port_accepts_the_bridge_range_whatever_the_golden_held():
    assert compare_text("ready port=6403 play=no", "ready port=6500 play=no", PORT) == []
    assert compare_text("ready port=6403 play=no", "ready port=6599 play=no", PORT) == []


@pytest.mark.parametrize("port", ["6499", "6600", "6403"])
def test_port_refuses_a_port_outside_the_bridge_range(port):
    assert compare_text("port=6500", f"port={port}", PORT) == [
        f"text line 1: port: expected a port in [6500, 6599], got '{port}'"]


def test_port_range_can_be_given_for_another_bridge():
    assert compare_text("port=6403", "port=6404", PORT, ports=range(6400, 6500)) == []


# ---- instance ids ---------------------------------------------------------------------------------------------------

def test_instance_ids_may_change_but_keep_their_agreement():
    golden = "a instanceID=10\nb instanceID=20\nc instanceID=10"

    assert compare_text(golden, "a instanceID=31\nb instanceID=32\nc instanceID=31", IDS) == []
    assert compare_text(golden, "a instanceID=31\nb instanceID=31\nc instanceID=31", IDS) == [
        "text line 1 instance_id#0 / text line 2 instance_id#1: instance_id: expected different objects "
        "(as in the golden), got 31 / 31",
        "text line 2 instance_id#1 / text line 3 instance_id#2: instance_id: expected different objects "
        "(as in the golden), got 31 / 31"]


def test_an_instance_id_of_zero_or_not_an_int_is_refused():
    assert compare_text("instanceID=10", "instanceID=0", IDS) == [
        "text line 1: instance_id: expected a non-zero int, got '0'"]
    assert compare_text("instanceID: 10", "instanceID: x1", {r"instanceID: (\S+)": "instance_id"}) == [
        "text line 1: instance_id: expected an int, got 'x1'"]


# ---- times, numbers, sequence ----------------------------------------------------------------------------------------

def test_a_time_token_must_lie_in_the_run_window():
    rules = {r"at=(\d+)": "unix_ms"}

    assert compare_text("at=5", "at=1005000", rules, WINDOW) == []
    assert compare_text("at=5", "at=2000000", rules, WINDOW) == [
        "text line 1: unix_ms: expected within the run [999500, 1010500], got '2000000'"]


def test_a_time_rule_without_a_window_is_refused():
    with pytest.raises(ValueError, match="RunWindow"):
        compare_text("at=1", "at=1", {r"at=(\d+)": "unix_ms"})


def test_a_duration_token_reads_seconds():
    rules = {r"\((\S+)s\)": "duration"}

    assert compare_text("EditMode: 0 pass (0.1s)", "EditMode: 0 pass (0.25s)", rules, WINDOW) == []
    assert compare_text("EditMode: 0 pass (0.1s)", "EditMode: 0 pass (99s)", rules, WINDOW) == [
        "text line 1: duration: expected in [0, 10.5] s, got '99'"]


def test_a_sequence_token_must_grow_from_an_earlier_output():
    rules = {r"sequence: (\d+)": "sequence"}

    assert compare_text("sequence: 3", "sequence: 8", rules, earlier="sequence: 7") == []
    assert compare_text("sequence: 3", "sequence: 7", rules, earlier="sequence: 7") == [
        "text line 1: sequence: expected greater than the earlier call's 7, got '7'"]


# ---- the rule table -------------------------------------------------------------------------------------------------

def test_patterns_are_derived_from_the_json_rules_on_named_leaves():
    table = {"json": {"go.create": {"data.instanceID": "instance_id", "data.counters.*": "non_negative_number"}}}

    rules = text_rules(table, "go.create")

    assert list(rules.values()) == ["instance_id"]
    assert compare_text("instanceID: 5\nname: A", "instanceID: 9\nname: A", rules) == []
    assert compare_text("x=1 instanceID=5", "x=1 instanceID=9", rules) == []


def test_bare_list_items_get_no_derived_pattern():
    table = {"json": {"editor.selection": {"data.assetGUIDs[*]": "guid", "data.objects[*].instanceID": "instance_id"}}}

    assert list(text_rules(table, "editor.selection").values()) == ["instance_id"]


def test_the_text_table_adds_patterns_for_differently_worded_tokens():
    table = {"json": {}, "text": {"status": {r"port=(\d+)": "port"}}}

    assert text_rules(table, "status") == {r"port=(\d+)": "port"}


def test_a_pattern_needs_exactly_one_capture_group():
    with pytest.raises(ValueError, match="one capture group"):
        text_rules({"text": {"status": {r"port=\d+": "port"}}}, "status")


def test_an_unknown_text_rule_is_refused():
    with pytest.raises(ValueError, match="unknown text rule"):
        text_rules({"text": {"status": {r"port=(\d+)": "exact"}}}, "status")


# ---- any_order ------------------------------------------------------------------------------------------------------

WINDOW_RULES = {r"^-$": "any_order", r"instanceID: (-?\d+)": "instance_id"}


def windows(*items):
    lines = []
    for title, x, instance_id in items:
        lines += ["-", f"  title: {title}", f"  x: {x}", f"  instanceID: {instance_id}"]
    return "\n".join(lines)


def test_any_order_accepts_the_same_items_in_another_order():
    golden = windows(("Scene", 0, 10), ("Game", 500, 20))

    assert compare_text(golden, windows(("Game", 500, 31), ("Scene", 0, 30)), WINDOW_RULES) == []


def test_any_order_still_compares_each_item_exactly():
    golden = windows(("Scene", 0, 10), ("Game", 500, 20))

    assert compare_text(golden, windows(("Game", 501, 31), ("Scene", 0, 30)), WINDOW_RULES) == [
        "text line 7: expected '  x: 500', got '  x: 501'"]


def test_any_order_keeps_the_instance_id_agreement_of_moved_items():
    golden = windows(("Scene", 0, 10), ("Game", 500, 10))

    assert compare_text(golden, windows(("Game", 500, 31), ("Scene", 0, 30)), WINDOW_RULES) == [
        "text line 4 instance_id#0 / text line 8 instance_id#1: instance_id: expected the same object "
        "(as in the golden), got 30 / 31"]


# ---- the shipped table ----------------------------------------------------------------------------------------------

@pytest.mark.parametrize("command", sorted(set(TABLE.get("json", {})) | set(TABLE.get("text", {}))))
def test_every_command_of_the_shipped_table_has_valid_text_rules(command):
    text_rules(TABLE, command)


def test_the_counters_pattern_takes_the_values_and_leaves_validity_and_units_exact():
    rules = text_rules(TABLE, "prof.get-counters")
    golden = "category: Render\ncounters:\n  Draw: 0\n  Draw_valid: true\n  Draw_unit: TimeNanoseconds"

    assert compare_text(golden, golden.replace("Draw: 0", "Draw: 1.5e+06"), rules) == []
    assert compare_text("  Render: Main Camera: 0", "  Render: Main Camera: 7", rules) == []
    assert compare_text("  IDXGISwapChain::Present: 0", "  IDXGISwapChain::Present: 7", rules) == []
    assert compare_text(golden, golden.replace("Draw_valid: true", "Draw_valid: false"), rules) == [
        "text line 4: expected '  Draw_valid: true', got '  Draw_valid: false'"]
    assert compare_text(golden, golden.replace("Draw: 0", "Draw: -1"), rules) == [
        "text line 3: non_negative_number: expected a number >= 0, got '-1'"]


def test_the_selection_pattern_takes_asset_guids_but_keeps_their_agreement():
    rules = text_rules(TABLE, "editor.selection")
    golden = "assetGUIDs:\n  - " + "a" * 32 + "\n  - " + "b" * 32

    assert compare_text(golden, golden.replace("a" * 32, "c" * 32), rules) == []
    assert compare_text(golden, golden.replace("b" * 32, "a" * 32), rules) == [
        "text line 2 guid#0 / text line 3 guid#1: guid: expected different objects (as in the golden), "
        f"got {'a' * 32!r} / {'a' * 32!r}"]
