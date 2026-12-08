"""The golden comparison's rules: each rule's pass case and each way it fails."""
import pytest

from tests.live.json_compare import RunWindow, compare, leaf_differences, load_rules

WINDOW = RunWindow(since_ms=1_000_000, until_ms=1_010_000, skew_ms=500)


def check(expected, actual, rule, path="data.v", **kwargs):
    return compare({"v": expected}, {"v": actual}, {path: rule}, kwargs.pop("window", WINDOW), **kwargs)


# ---- exact comparison ---------------------------------------------------------------------------------------------

def test_identical_documents_have_no_differences():
    assert compare({"a": 1, "b": [1, "x", None]}, {"a": 1, "b": [1, "x", None]}) == []


def test_a_leaf_without_a_rule_must_be_equal():
    assert compare({"a": 1}, {"a": 2}) == ["data.a: expected 1, got 2"]


def test_a_type_change_is_reported():
    assert compare({"a": 1}, {"a": "1"}) == ["data.a: expected int 1, got string '1'"]


def test_missing_and_unexpected_keys_are_reported():
    assert compare({"a": 1, "b": 2}, {"a": 1, "c": 2}) == ["data.b: missing", "data.c: unexpected key"]


def test_a_different_key_order_is_reported():
    assert compare({"a": 1, "b": 2}, {"b": 2, "a": 1}) == ["data: key order differs: expected ['a', 'b'], got ['b', 'a']"]


def test_a_different_list_length_is_reported():
    assert compare([1, 2], [1]) == ["data: expected 2 items, got 1"]


def test_leaf_differences_lists_the_paths_that_changed():
    assert leaf_differences({"a": 1, "b": [1, 2]}, {"a": 1, "b": [1, 3]}) == ["data.b[1]"]


def test_a_golden_null_is_compared_exactly_even_with_a_rule():
    assert check(None, None, "unix_ms") == []
    assert check(None, 5, "unix_ms") == ["data.v: expected null None, got int 5"]


def test_a_wildcard_rule_path_matches_every_list_index():
    golden = {"items": [{"id": 1}, {"id": 2}]}
    actual = {"items": [{"id": 7}, {"id": 8}]}

    assert compare(golden, actual, {"data.items[*].id": "instance_id"}) == []


def test_an_unknown_rule_is_refused():
    with pytest.raises(ValueError, match="unknown rule"):
        compare({}, {}, {"data.v": "anything_goes"})


def test_a_time_rule_without_a_window_is_refused():
    with pytest.raises(ValueError, match="RunWindow"):
        compare({"v": 1}, {"v": 1}, {"data.v": "unix_ms"})


def test_load_rules_reads_one_commands_table_and_validates_it():
    table = {"json": {"status": {"data.sequence": "sequence"}, "bad": {"data.x": "nope"}}}

    assert load_rules(table, "status") == {"data.sequence": "sequence"}
    assert load_rules(table, "other") == {}
    with pytest.raises(ValueError):
        load_rules(table, "bad")


# ---- instance_id --------------------------------------------------------------------------------------------------

def test_instance_id_accepts_any_non_zero_int():
    assert check(-1814, 66524, "instance_id") == []


@pytest.mark.parametrize("value", [0, "123", 1.5, True, None])
def test_instance_id_refuses_zero_and_non_ints(value):
    assert check(5, value, "instance_id") != []


def test_instance_ids_of_the_same_object_must_stay_equal():
    rules = {"data.originalId": "instance_id", "data.copy.instanceID": "instance_id", "data.copy.parent": "instance_id"}
    golden = {"originalId": 10, "copy": {"instanceID": 20, "parent": 10}}

    assert compare(golden, {"originalId": 30, "copy": {"instanceID": 40, "parent": 30}}, rules) == []
    problems = compare(golden, {"originalId": 30, "copy": {"instanceID": 40, "parent": 31}}, rules)
    assert problems == ["data.originalId / data.copy.parent: instance_id: expected the same object (as in the golden), "
                        "got 30 / 31"]


def test_instance_ids_of_different_objects_must_stay_different():
    rules = {"data.a": "instance_id", "data.b": "instance_id"}

    problems = compare({"a": 10, "b": 20}, {"a": 30, "b": 30}, rules)

    assert problems == ["data.a / data.b: instance_id: expected different objects (as in the golden), got 30 / 30"]


# ---- guid ---------------------------------------------------------------------------------------------------------

def test_guid_accepts_32_lowercase_hex_digits():
    assert check("b880cb3a92a6a284aa0f5b84d29b32e6", "031a62e45b9bb9f47adea063b11f51fe", "guid") == []


@pytest.mark.parametrize("value", ["031A62E45B9BB9F47ADEA063B11F51FE", "031a62e4", "", 5])
def test_guid_refuses_other_shapes(value):
    assert check("b880cb3a92a6a284aa0f5b84d29b32e6", value, "guid") != []


def test_guids_of_the_same_asset_must_stay_equal_and_different_assets_different():
    rules = {"data.a": "guid", "data.b": "guid", "data.c": "guid"}
    golden = {"a": "1" * 32, "b": "1" * 32, "c": "2" * 32}

    assert compare(golden, {"a": "3" * 32, "b": "3" * 32, "c": "4" * 32}, rules) == []
    assert compare(golden, {"a": "3" * 32, "b": "5" * 32, "c": "3" * 32}, rules) == [
        f"data.a / data.b: guid: expected the same object (as in the golden), got {'3' * 32!r} / {'5' * 32!r}",
        f"data.a / data.c: guid: expected different objects (as in the golden), got {'3' * 32!r} / {'3' * 32!r}"]


# ---- key wildcard -------------------------------------------------------------------------------------------------

def test_a_trailing_key_wildcard_covers_every_key_of_a_map():
    golden = {"counters": {"Gfx.DrawDynamic": 10, "GPU Frame Time": 5}, "category": "Render"}
    actual = {"counters": {"Gfx.DrawDynamic": 0, "GPU Frame Time": 7}, "category": "Render"}

    assert compare(golden, actual, {"data.counters.*": "non_negative_number"}) == []
    assert compare(golden, {**actual, "category": "CPU"}, {"data.counters.*": "non_negative_number"}) == [
        "data.category: expected 'Render', got 'CPU'"]


def test_a_key_wildcard_can_carry_a_suffix():
    golden = {"counters": {"Gfx.DrawDynamic_unit": "Count", "Gfx.DrawDynamic": 10}}

    assert compare(golden, {"counters": {"Gfx.DrawDynamic_unit": "Bytes", "Gfx.DrawDynamic": 10}},
                   {"data.counters.*_unit": "exact"}) == ["data.counters.Gfx.DrawDynamic_unit: expected 'Count', got 'Bytes'"]


# ---- exact and rule precedence ------------------------------------------------------------------------------------

COUNTER_RULES = {"data.counters.*": "non_negative_number", "data.counters.*_unit": "exact",
                 "data.counters.*_valid": "exact"}


def test_the_most_specific_rule_path_wins_and_exact_compares_the_value():
    golden = {"counters": {"RenderLoop": 57500, "RenderLoop_unit": "TimeNanoseconds", "RenderLoop_valid": True}}
    actual = {"counters": {"RenderLoop": 72700, "RenderLoop_unit": "TimeNanoseconds", "RenderLoop_valid": True}}

    assert compare(golden, actual, COUNTER_RULES) == []


def test_an_exact_leaf_under_a_broader_rule_must_still_be_equal():
    golden = {"counters": {"RenderLoop": 57500, "RenderLoop_unit": "TimeNanoseconds", "RenderLoop_valid": True}}
    actual = {"counters": {"RenderLoop": 72700, "RenderLoop_unit": "TimeNanoseconds", "RenderLoop_valid": False}}

    assert compare(golden, actual, COUNTER_RULES) == ["data.counters.RenderLoop_valid: expected True, got False"]


# ---- unix_ms / unix_ms_past ---------------------------------------------------------------------------------------

@pytest.mark.parametrize("value", [1_000_000, 1_010_000, 999_500, 1_010_500])
def test_unix_ms_accepts_the_run_window_with_skew(value):
    assert check(1, value, "unix_ms") == []


@pytest.mark.parametrize("value", [999_499, 1_010_501, 1_005_000.0, "1005000"])
def test_unix_ms_refuses_values_outside_the_window_or_not_ints(value):
    assert check(1, value, "unix_ms") != []


@pytest.mark.parametrize("value", [1, 5_000, 1_010_500])
def test_unix_ms_past_accepts_older_values_up_to_the_runs_end(value):
    assert check(1, value, "unix_ms_past") == []


@pytest.mark.parametrize("value", [0, -5, 1_010_501, 5.0])
def test_unix_ms_past_refuses_zero_future_and_non_ints(value):
    assert check(1, value, "unix_ms_past") != []


# ---- iso_time -----------------------------------------------------------------------------------------------------

@pytest.mark.parametrize("value", ["1970-01-01T00:16:40.0000000Z", "1970-01-01T00:16:50Z", "1970-01-01T00:00:01+00:00"])
def test_iso_time_accepts_utc_times_not_in_the_future(value):
    assert check("2026-01-01T00:00:00Z", value, "iso_time") == []


@pytest.mark.parametrize("value", [
    "1970-01-01T00:16:51Z",  # after the run's end + skew
    "1970-01-01T07:16:40+07:00",  # not UTC
    "1970-01-01 00:16:40Z",  # not ISO-8601's T
    "yesterday",
    12345,
])
def test_iso_time_refuses_future_non_utc_and_malformed_times(value):
    assert check("2026-01-01T00:00:00Z", value, "iso_time") != []


# ---- sequence -----------------------------------------------------------------------------------------------------

def test_sequence_accepts_a_positive_int():
    assert check(11, 3, "sequence") == []


@pytest.mark.parametrize("value", [0, -1, 2.0, "3"])
def test_sequence_refuses_non_positive_and_non_ints(value):
    assert check(11, value, "sequence") != []


def test_sequence_must_grow_from_an_earlier_call():
    assert check(11, 5, "sequence", earlier={"v": 4}) == []
    assert check(11, 4, "sequence", earlier={"v": 4}) == [
        "data.v: sequence: expected greater than the earlier call's 4, got 4"]


# ---- non_negative_number ------------------------------------------------------------------------------------------

@pytest.mark.parametrize("value", [0, 12, 0.0, 3.5])
def test_non_negative_number_accepts_ints_and_floats_from_zero(value):
    assert check(1.5, value, "non_negative_number") == []


@pytest.mark.parametrize("value", [-0.1, -1, "1", True])
def test_non_negative_number_refuses_negatives_and_non_numbers(value):
    assert check(1.5, value, "non_negative_number") != []


# ---- job_id -------------------------------------------------------------------------------------------------------

def test_job_id_accepts_32_lowercase_hex_digits():
    assert check("321f9d07ed0d436b97d7c4231b753e5f", "8a974e2b1c3742828edabe148734d46a", "job_id") == []


@pytest.mark.parametrize("value", ["8A974E2B1C3742828EDABE148734D46A", "8a974e2b", "8a974e2b-1c37-4282-8eda-be148734d46a", 5])
def test_job_id_refuses_other_shapes(value):
    assert check("321f9d07ed0d436b97d7c4231b753e5f", value, "job_id") != []


# ---- duration -----------------------------------------------------------------------------------------------------

@pytest.mark.parametrize("value", [0, 0.0095, 10.5])
def test_duration_accepts_seconds_within_the_run(value):
    assert check(0.5, value, "duration") == []


@pytest.mark.parametrize("value", [-0.1, 10.6, "1"])
def test_duration_refuses_negative_longer_than_the_run_and_non_numbers(value):
    assert check(0.5, value, "duration") != []


# ---- any_order ----------------------------------------------------------------------------------------------------

WINDOWS_RULES = {"data": "any_order", "data[*].instanceID": "instance_id"}


def window(title, x, instance_id):
    return {"title": title, "x": x, "instanceID": instance_id}


def test_any_order_accepts_the_same_items_in_another_order():
    golden = [window("Scene", 0, 10), window("Game", 500, 20)]
    actual = [window("Game", 500, 31), window("Scene", 0, 30)]

    assert compare(golden, actual, WINDOWS_RULES) == []


def test_any_order_still_compares_each_item_exactly():
    golden = [window("Scene", 0, 10), window("Game", 500, 20)]
    actual = [window("Game", 501, 31), window("Scene", 0, 30)]

    assert compare(golden, actual, WINDOWS_RULES) == [
        "data[1]: any_order: no item matches {'title': 'Game', 'x': 500, 'instanceID': 20}",
        "data: any_order: unexpected item {'title': 'Game', 'x': 501, 'instanceID': 31}"]


def test_any_order_reports_a_different_item_count():
    golden = [window("Scene", 0, 10)]
    actual = [window("Scene", 0, 30), window("Game", 500, 31)]

    assert compare(golden, actual, WINDOWS_RULES) == ["data: expected 1 items, got 2"]


def test_any_order_keeps_the_instance_id_agreement_of_paired_items():
    golden = [window("Scene", 0, 10), window("Game", 500, 10)]
    actual = [window("Game", 500, 31), window("Scene", 0, 30)]

    assert compare(golden, actual, WINDOWS_RULES) == [
        "data[0].instanceID / data[1].instanceID: instance_id: expected the same object (as in the golden), got 30 / 31"]


def test_any_order_on_a_non_list_is_a_violation():
    assert compare({"v": [1]}, {"v": 1}, {"data.v": "any_order"}) == [
        "data.v: any_order: expected two lists, got list / int"]
