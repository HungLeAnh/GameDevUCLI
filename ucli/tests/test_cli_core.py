import io
import json

import pytest

from tests.fakes import FakeBridge
from ucli import cli, registry
from ucli.registry import Arg, Spec

EDITOR_STATE = {
    "unity": {"unity_version": "2022.3.62f3"},
    "editor": {"play_mode": {"is_playing": True, "is_paused": False}},
    "compilation": {"is_compiling": False, "is_domain_reload_pending": False},
    "assets": {"is_updating": False},
}


def run(capsys, *argv) -> tuple[int, str]:
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


def sent_commands(bridge) -> list[tuple[str, dict]]:
    return bridge.requests


# ---- status -------------------------------------------------------------------------------

def test_status_prints_one_line_with_version_port_play_and_compiling(fake_project, capsys):
    fake_project.bridge.respond("status", EDITOR_STATE)
    code, out = run(capsys, "status")
    assert code == 0
    assert out == f"ready 2022.3.62f3 port={fake_project.bridge.port} play=yes compiling=no\n"


def test_status_reports_busy_while_compiling(fake_project, capsys):
    state = json.loads(json.dumps(EDITOR_STATE))
    state["compilation"]["is_compiling"] = True
    state["editor"]["play_mode"]["is_playing"] = False
    fake_project.bridge.respond("status", state)
    code, out = run(capsys, "status")
    assert out == f"busy 2022.3.62f3 port={fake_project.bridge.port} play=no compiling=yes\n"


def test_status_outside_a_project_exits_3_with_use_project_hint(tmp_path, monkeypatch, capsys):
    monkeypatch.chdir(tmp_path)
    monkeypatch.delenv("UCLI_PROJECT", raising=False)
    code, out = run(capsys, "status")
    assert code == 3
    assert out == "error: not inside a Unity project (use --project)\n"


def test_project_flag_selects_the_project_from_anywhere(fake_project, tmp_path, monkeypatch, capsys):
    fake_project.bridge.respond("status", EDITOR_STATE)
    monkeypatch.chdir(tmp_path)
    code, out = run(capsys, "--project", str(fake_project.root), "status")
    assert code == 0 and out.startswith("ready ")


def test_status_sends_the_status_wire_type_with_the_session_token(fake_project, capsys):
    fake_project.bridge.respond("status", EDITOR_STATE)
    run(capsys, "status")
    envelope, = fake_project.bridge.envelopes
    assert (envelope["type"], envelope["params"], envelope["token"]) == ("status", {}, fake_project.bridge.token)


def test_status_with_the_editor_closed_says_not_running_and_exits_3(fake_project, capsys):
    fake_project.bridge.quit()
    code, out = run(capsys, "status")
    assert (code, out) == (3, "error: Unity Editor not running for this project\n")


def test_status_after_an_editor_crash_says_not_running_and_removes_the_stale_discovery_file(fake_project, capsys):
    fake_project.bridge.crash()
    code, out = run(capsys, "status")
    assert (code, out) == (3, "error: Unity Editor not running for this project\n")
    assert not fake_project.bridge.discovery_file.exists()


def test_status_with_the_bridge_turned_off_says_disabled(fake_project, capsys):
    fake_project.bridge.disable()
    code, out = run(capsys, "status")
    assert code == 3
    assert out.startswith("error: the ucli bridge is turned off in this Editor")


def test_status_port_flag_overrides_discovery(fake_project, capsys):
    with FakeBridge() as other:
        other.token = fake_project.bridge.token  # the same Editor session, reached on another port
        other.respond("status", EDITOR_STATE)
        code, out = run(capsys, "--port", str(other.port), "status")
    assert (code, out) == (0, f"ready 2022.3.62f3 port={other.port} play=yes compiling=no\n")
    assert fake_project.bridge.requests == []


# ---- call ---------------------------------------------------------------------------------

def test_call_sends_values_as_json_when_valid_and_strings_otherwise(fake_project, capsys):
    fake_project.bridge.respond("go.find", {})
    run(capsys, "call", "go.find", "searchTerm=Main Camera", "count=3",
        "ratio=1.5", "active=true", 'tags=["a","b"]', "empty=null", "path=/Root/Child")
    (tool, params), = fake_project.bridge.requests
    assert tool == "go.find"
    assert params == {"searchTerm": "Main Camera", "count": 3, "ratio": 1.5, "active": True,
                      "tags": ["a", "b"], "empty": None, "path": "/Root/Child"}


def test_call_builds_nested_objects_from_dotted_keys(fake_project, capsys):
    fake_project.bridge.respond("comp.set", {})
    run(capsys, "call", "comp.set", "properties.speed=2", "properties.target.name=Boss", "target=Player")
    _, params = fake_project.bridge.requests[0]
    assert params == {"properties": {"speed": 2, "target": {"name": "Boss"}}, "target": "Player"}


def test_call_without_any_params_sends_empty_params(fake_project, capsys):
    fake_project.bridge.respond("editor.state", {"a": 1})
    run(capsys, "call", "editor.state")
    assert fake_project.bridge.requests == [("editor.state", {})]


def test_call_prints_compact_render_of_result_data(fake_project, capsys):
    fake_project.bridge.respond("t", {"name": "Cube", "pos": {"x": 1.0, "y": 2.5, "z": 0}, "empty": "", "none": None})
    code, out = run(capsys, "call", "t")
    assert code == 0
    assert out == "name: Cube\npos: (1,2.5,0)\n"


def test_call_prints_the_message_when_data_is_empty(fake_project, capsys):
    fake_project.bridge.respond("editor.play", None, "Entered play mode.")
    code, out = run(capsys, "call", "editor.play")
    assert (code, out) == (0, "Entered play mode.\n")


def test_json_flag_prints_raw_data(fake_project, capsys):
    fake_project.bridge.respond("t", {"a": 1, "b": [1, 2]})
    code, out = run(capsys, "call", "t", "--json")
    assert json.loads(out) == {"a": 1, "b": [1, 2]}


def test_global_flags_are_accepted_after_the_command_too(fake_project, capsys):
    fake_project.bridge.respond("t", {"a": 1})
    code, out = run(capsys, "call", "t", "--json", "--timeout", "5")
    assert code == 0 and json.loads(out) == {"a": 1}


def test_max_chars_truncates_the_output_only_when_asked(fake_project, capsys):
    fake_project.bridge.respond("t", {"text": "x" * 500})
    _, full = run(capsys, "call", "t")
    _, cut = run(capsys, "call", "t", "--max-chars", "40")
    assert len(full) > 500
    assert cut.startswith("text: " + "x" * 34) and "truncated" in cut and len(cut) < 120


def test_fields_flag_keeps_only_the_requested_keys(fake_project, capsys):
    fake_project.bridge.respond("t", {"a": 1, "b": 2, "c": 3})
    _, out = run(capsys, "call", "t", "--fields", "a,c")
    assert out == "a: 1\nc: 3\n"


def test_limit_flag_collapses_long_lists_with_a_more_marker(fake_project, capsys):
    fake_project.bridge.respond("t", {"items": list(range(10))})
    _, out = run(capsys, "call", "t", "--limit", "3")
    assert out.splitlines()[-1].strip() == "… +7 more (--limit)"
    assert "- 2" in out and "- 3" not in out


def test_tool_failure_prints_one_error_line_and_exits_1(fake_project, capsys):
    fake_project.bridge.respond_failure("t", "Scene not found")
    code, out = run(capsys, "call", "t")
    assert (code, out) == (1, "error: Scene not found\n")


def test_unknown_bridge_tool_exits_1(fake_project, capsys):
    code, out = run(capsys, "call", "no_such_tool")
    assert code == 1 and out.startswith("error: ")


def test_call_without_a_tool_is_a_usage_error_exit_2(fake_project, capsys):
    code, out = run(capsys, "call")
    assert code == 2 and out.startswith("error: ")


def test_call_with_a_token_that_is_not_key_value_is_a_usage_error(fake_project, capsys):
    code, out = run(capsys, "call", "t", "oops")
    assert code == 2 and "key=value" in out


def test_slow_tool_exits_4(fake_project, capsys):
    import time
    fake_project.bridge.respond_with("slow", lambda p: time.sleep(0.5) or {"status": "success", "result": {"success": True}})
    code, out = run(capsys, "call", "slow", "--timeout", "0.15")
    assert code == 4 and out.startswith("error: ")


def test_unknown_command_is_a_usage_error_exit_2(fake_project, capsys):
    code, out = run(capsys, "frobnicate")
    assert code == 2 and "unknown command 'frobnicate'" in out


def test_quiet_suppresses_success_output(fake_project, capsys):
    fake_project.bridge.respond("t", {"a": 1})
    code, out = run(capsys, "call", "t", "-q")
    assert (code, out) == (0, "")


def test_errors_show_no_traceback_unless_verbose(fake_project, capsys, monkeypatch):
    import ucli.groups.core as core
    monkeypatch.setattr(core, "run_status", lambda ctx, params: 1 / 0)
    spec = registry.find("status", None)
    monkeypatch.setattr(spec, "handler", core.run_status)
    code, out = run(capsys, "status")
    assert code == 1 and out.startswith("error: ") and "Traceback" not in out


# ---- batch --------------------------------------------------------------------------------

def feed_stdin(monkeypatch, text):
    monkeypatch.setattr("sys.stdin", io.StringIO(text))


def test_consecutive_bridge_lines_are_sent_as_one_batch(fake_project, monkeypatch, capsys):
    bridge = fake_project.bridge
    bridge.respond("scene.active", {"scene": "Main"})
    bridge.respond("editor.play", None, "Entered play mode.")
    feed_stdin(monkeypatch, "# set up\ncall scene.active\n\ncall editor.play\n")
    code, out = run(capsys, "batch")
    envelopes = bridge.requests_of("bridge.batch")
    assert code == 0 and len(envelopes) == 1
    assert envelopes[0]["commands"] == [{"type": "scene.active", "params": {}}, {"type": "editor.play", "params": {}}]
    assert envelopes[0]["stop_on_error"] is False
    assert out == "[1] scene: Main\n[2] Entered play mode.\n"


def test_a_spec_line_is_batched_under_its_wire_type_and_keys(fake_project, monkeypatch, capsys):
    fake_project.bridge.respond("asset.info", {"path": "Assets/A.mat"})
    feed_stdin(monkeypatch, "asset info Assets/A.mat --preview\n")
    run(capsys, "batch")
    assert fake_project.bridge.requests_of("bridge.batch")[0]["commands"] == [
        {"type": "asset.info", "params": {"path": "Assets/A.mat", "generatePreview": True}}]


def test_batch_runs_a_local_line_between_two_bridge_runs_in_order(fake_project, monkeypatch, capsys):
    bridge = fake_project.bridge
    bridge.respond("a", {"v": 1})
    bridge.respond("b", {"v": 2})
    bridge.respond("status", EDITOR_STATE)
    feed_stdin(monkeypatch, "call a\nstatus\ncall b\n")
    code, out = run(capsys, "batch")
    lines = out.splitlines()
    assert code == 0
    assert lines[0] == "[1] v: 1"
    assert lines[1].startswith("[2] ready 2022.3.62f3")
    assert lines[2] == "[3] v: 2"
    assert len(bridge.requests_of("bridge.batch")) == 2
    assert len(bridge.requests_of("a")) == 1 and len(bridge.requests_of("b")) == 1


def test_batch_reads_a_file_with_f(fake_project, tmp_path, capsys):
    fake_project.bridge.respond("a", {"v": 1})
    script = tmp_path / "script.ucli"
    script.write_text("# comment only line\ncall a\n", encoding="utf-8")
    code, out = run(capsys, "batch", "-f", str(script))
    assert (code, out) == (0, "[1] v: 1\n")


def test_batch_marks_failed_lines_and_exits_1(fake_project, monkeypatch, capsys):
    bridge = fake_project.bridge
    bridge.respond("a", {"v": 1})
    bridge.respond_failure("b", "boom")
    bridge.respond("c", {"v": 3})
    feed_stdin(monkeypatch, "call a\ncall b\ncall c\n")
    code, out = run(capsys, "batch")
    assert code == 1
    assert out.splitlines() == ["[1] v: 1", "[2] error: boom", "[3] v: 3"]
    assert bridge.requests_of("bridge.batch")[0]["stop_on_error"] is False


def test_a_protocol_failure_of_one_command_is_that_lines_error(fake_project, monkeypatch, capsys):
    bridge = fake_project.bridge
    bridge.respond("a", {"v": 1})
    feed_stdin(monkeypatch, "call a\ncall nope\ncall a\n")
    code, out = run(capsys, "batch")
    assert code == 1
    assert out.splitlines() == ["[1] v: 1", "[2] error: unknown tool nope", "[3] v: 1"]


def test_stop_on_error_sets_the_flag_and_reports_only_what_ran(fake_project, monkeypatch, capsys):
    bridge = fake_project.bridge
    bridge.respond("a", {"v": 1})
    bridge.respond_failure("b", "boom")
    bridge.respond("c", {"v": 3})
    feed_stdin(monkeypatch, "call a\ncall b\ncall c\n")
    code, out = run(capsys, "batch", "--stop-on-error")
    assert code == 1
    assert bridge.requests_of("bridge.batch")[0]["stop_on_error"] is True
    assert out.splitlines() == ["[1] v: 1", "[2] error: boom"]
    assert bridge.requests_of("c") == []


def test_usage_error_on_any_line_aborts_before_anything_is_sent(fake_project, monkeypatch, capsys):
    fake_project.bridge.respond("a", {"v": 1})
    feed_stdin(monkeypatch, "call a\ncall\ncall a\n")
    code, out = run(capsys, "batch")
    assert code == 2
    assert out.startswith("error: line 2:")
    assert fake_project.bridge.requests == []


def test_batch_lines_support_quoted_values(fake_project, monkeypatch, capsys):
    fake_project.bridge.respond("a", {})
    feed_stdin(monkeypatch, 'call a name="Main Camera" path=\'/A B/C\'\n')
    run(capsys, "batch")
    assert fake_project.bridge.requests[-1] == ("a", {"name": "Main Camera", "path": "/A B/C"})


def test_batch_splits_runs_longer_than_the_bridge_limit(fake_project, monkeypatch, capsys):
    fake_project.bridge.respond("a", {"v": 1})
    feed_stdin(monkeypatch, "call a\n" * 30)
    code, out = run(capsys, "batch")
    sizes = [len(p["commands"]) for p in fake_project.bridge.requests_of("bridge.batch")]
    assert code == 0 and sizes == [25, 5]
    assert out.splitlines()[-1] == "[30] v: 1"


def test_stop_on_error_does_not_send_the_next_chunk(fake_project, monkeypatch, capsys):
    fake_project.bridge.respond_failure("a", "boom")
    feed_stdin(monkeypatch, "call a\n" * 30)
    code, out = run(capsys, "batch", "--stop-on-error")
    assert code == 1
    assert len(fake_project.bridge.requests_of("bridge.batch")) == 1
    assert out.splitlines() == ["[1] error: boom"]


# ---- help ---------------------------------------------------------------------------------

@pytest.fixture
def demo_specs(monkeypatch):
    monkeypatch.setattr(registry, "_specs", dict(registry._specs))
    registry.register(Spec(group="demo", name="spin", route="bridge", tool="manage_demo", action="spin",
                           help="Spin the demo", args=[
                               Arg("target", None, "pos", "str", required=True, help="what to spin"),
                               Arg("speed", None, "opt", "float", help="rpm"),
                               Arg("loop", None, "flag", "bool", help="keep going")]))
    registry.register(Spec(group="demo", name="stop", route="bridge", tool="manage_demo", action="stop", help="Stop it"))


def test_help_lists_every_group_on_one_line_each(capsys):
    code, out = run(capsys, "help")
    lines = out.splitlines()
    assert code == 0
    for group in ("status", "call", "batch", "help"):
        assert sum(1 for line in lines if line.split()[0] == group) == 1


def test_help_for_a_group_lists_its_actions_with_their_args(demo_specs, capsys):
    code, out = run(capsys, "help", "demo")
    lines = out.splitlines()
    assert code == 0 and len(lines) == 2
    assert lines[0].startswith("demo spin <target> [--speed X] [--loop]")
    assert "Spin the demo" in lines[0]
    assert lines[1].startswith("demo stop") and "Stop it" in lines[1]


def test_help_for_a_top_level_command_shows_its_usage(capsys):
    code, out = run(capsys, "help", "call")
    assert code == 0
    assert out.splitlines()[0].startswith("call <tool>")


def test_help_for_an_unknown_group_is_a_usage_error(capsys):
    code, out = run(capsys, "help", "nope")
    assert code == 2 and out.startswith("error: ")


@pytest.mark.parametrize("flag", ["--help", "-h"])
def test_help_flag_after_a_command_shows_that_groups_help(demo_specs, capsys, flag):
    expected = run(capsys, "help", "demo")
    assert run(capsys, "demo", "spin", flag) == expected
    assert run(capsys, "demo", flag) == expected


def test_help_flag_alone_lists_the_groups(capsys):
    assert run(capsys, "--help") == run(capsys, "help")


def test_help_flag_after_a_bare_double_dash_is_an_argument_not_a_help_request(capsys):
    assert cli.help_request(["exec", "--", "--help"]) is None
    assert cli.help_request(["console", "--help"]) == ["help", "console"]


# ---- registry / parsing -------------------------------------------------------------------

def test_importing_the_cli_and_core_specs_does_not_load_argparse():
    import subprocess
    import sys
    probe = "import sys, ucli.cli, ucli.groups.core; print('argparse' in sys.modules)"
    out = subprocess.run([sys.executable, "-c", probe], capture_output=True, text=True, check=True).stdout
    assert out.strip() == "False"


def test_option_and_flag_args_map_to_bridge_keys(demo_specs):
    spec = registry.find("demo", "spin")
    params = registry.parse_params(spec, ["cube", "--speed", "2.5", "--loop"])
    assert params == {"action": "spin", "target": "cube", "speed": 2.5, "loop": True}


def test_csv_and_json_arg_types_are_decoded(monkeypatch):
    monkeypatch.setattr(registry, "_specs", dict(registry._specs))
    registry.register(Spec(group="demo2", name="x", route="bridge", tool="t", args=[
        Arg("tags", None, "opt", "csv"), Arg("props", "properties", "opt", "json")]))
    params = registry.parse_params(registry.find("demo2", "x"), ["--tags", "a,b", "--props", '{"k": 1}'])
    assert params == {"tags": ["a", "b"], "properties": {"k": 1}}


def test_missing_required_positional_is_a_usage_error(demo_specs):
    from ucli.context import UcliError
    with pytest.raises(UcliError) as caught:
        registry.parse_params(registry.find("demo", "spin"), [])
    assert caught.value.exit_code == 2


# ---- option values reaching the tool ----------------------------------------------------------

def test_an_explicit_false_for_a_boolean_option_is_sent_not_dropped():
    spec = Spec(group="t", name=None, route="bridge", tool="t",
                args=[Arg("active", "setActive", "opt", "bool"), Arg("force", "force", "flag", "bool")])
    assert registry.parse_params(spec, ["--active", "false"]) == {"setActive": False}


def test_repeatable_kv_option_builds_a_nested_object_with_coerced_values():
    spec = Spec(group="t", name=None, route="bridge", tool="t", args=[Arg("set", "props", "opt", "kv")])
    params = registry.parse_params(spec, ["--set", "Light.range=3.5", "--set", "Light.enabled=true", "--set", "name=x"])
    assert params == {"props": {"Light": {"range": 3.5, "enabled": True}, "name": "x"}}
