"""The script service (`ucli.script`), the dsl helpers and `runner.call_agent_data`: small units, no wire."""
import pytest

from ucli import registry, runner, script
from ucli.context import EXIT_FAILED, Context, Result, UcliError
from ucli.groups import dsl


def line_with(handler, ordinal=1):
    spec = registry.Spec(group="t", name=None, route="local", handler=handler)
    return script.BatchLine(ordinal, spec, {})


def ok(text):
    return lambda ctx, params: Result(True, text, {"t": text})


def failing(ctx, params):
    return Result(False, "boom", None, EXIT_FAILED)


def render_plain(line, outcome):
    return f"{line.ordinal}:{outcome.text}"


# ---- run_lines -----------------------------------------------------------------------------------

def test_run_lines_joins_the_rendered_outcomes_and_succeeds_when_all_pass():
    runs = [[line_with(ok("a"), 1)], [line_with(ok("b"), 2)]]
    result = script.run_lines(Context(), runs, False, render_plain)
    assert (result.ok, result.text, result.exit_code) == (True, "1:a\n2:b", 0)
    assert result.data == [{"t": "a"}, {"t": "b"}]


def test_run_lines_keeps_going_after_a_failure_unless_told_to_stop():
    runs = [[line_with(failing, 1)], [line_with(ok("b"), 2)]]
    result = script.run_lines(Context(), runs, False, render_plain)
    assert (result.ok, result.exit_code) == (False, EXIT_FAILED)
    assert result.text == "1:boom\n2:b"


def test_run_lines_stops_after_the_first_failing_run_with_stop_on_error():
    runs = [[line_with(failing, 1)], [line_with(ok("b"), 2)]]
    result = script.run_lines(Context(), runs, True, render_plain)
    assert (result.ok, result.text) == (False, "1:boom")


def test_run_lines_hands_a_whole_run_to_the_executor():
    seen = []

    def execute_run(ctx, run):
        seen.append(len(run))
        return [Result(True, "x") for _ in run]

    runs = [[line_with(ok("a"), 1), line_with(ok("b"), 2)]]
    script.run_lines(Context(), runs, False, render_plain, execute_run)
    assert seen == [2]


def test_run_line_turns_a_usage_error_into_a_failed_outcome_with_its_exit_code():
    def usage(ctx, params):
        raise UcliError("bad", 2)

    outcome = script.run_line(Context(), line_with(usage))
    assert (outcome.ok, outcome.text, outcome.exit_code) == (False, "error: bad", 2)


# ---- dsl helpers ---------------------------------------------------------------------------------

def test_target_arg_is_a_required_positional_named_target_with_the_given_help():
    arg = dsl.target_arg(help="volume name")
    assert (arg.name, arg.kind, arg.required, arg.help) == ("target", "pos", True, "volume name")


def test_search_method_opt_sends_the_camel_case_key_by_default():
    arg = dsl.search_method_opt()
    assert (arg.name, arg.param_key, arg.kind) == ("by", "searchMethod", "opt")


def test_search_method_opt_can_send_the_snake_case_key_physics_uses():
    assert dsl.search_method_opt(key="search_method").param_key == "search_method"


def test_search_method_opt_takes_its_choices_help():
    assert dsl.search_method_opt("by_name|by_component").help == "by_name|by_component"


def test_tool_group_registers_one_bridge_action_under_the_kebab_case_word(monkeypatch):
    monkeypatch.setattr(registry, "_specs", {})
    action = dsl.tool_group("zz", "manage_zz")
    spec = action("do_it", [dsl.flag("now")], help="does it")
    assert (spec.group, spec.name, spec.tool, spec.action, spec.help) == ("zz", "do-it", "manage_zz", "do_it", "does it")
    assert registry.find("zz", "do-it") is spec


def test_tool_group_action_accepts_a_name_override(monkeypatch):
    monkeypatch.setattr(registry, "_specs", {})
    spec = dsl.tool_group("zz", "manage_zz")("build", name="build")
    assert spec.name == "build"


# ---- call_agent_data -----------------------------------------------------------------------------

def test_call_agent_data_returns_the_reply_data_or_an_empty_dict(monkeypatch):
    replies = iter([{"data": {"a": 1}}, {"message": "no data"}, {"data": None}])
    monkeypatch.setattr(runner, "call_agent", lambda ctx, op, params, wait=None: next(replies))
    assert [runner.call_agent_data(Context(), "x", {}) for _ in range(3)] == [{"a": 1}, {}, {}]


# ---- formatter lookup ----------------------------------------------------------------------------

def test_format_result_finds_an_editor_formatter_without_the_caller_importing_formatters():
    from ucli.output import format_result
    assert format_result("reflect_value", {"value": ""}, Context()) == "(empty)"


def test_format_result_rejects_an_unknown_formatter_as_a_usage_error():
    from ucli.output import format_result
    with pytest.raises(UcliError) as caught:
        format_result("nope", {}, Context())
    assert caught.value.exit_code == 2
