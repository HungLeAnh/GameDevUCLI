"""Slice 2: the Editor groups, their formatters and their polling handlers, against FakeBridge.

Payloads come from tests/fixtures (recorded from a live Editor; see the README there).
"""
import copy
import json
from pathlib import Path

import pytest

from tests.fakes import success
from ucli import cli, formatters
from ucli.context import Context
from ucli.groups import refresh as refresh_group
from ucli.groups import test as test_group

FIXTURES = Path(__file__).parent / "fixtures"


def fixture(name):
    return json.loads((FIXTURES / name).read_text(encoding="utf-8"))


def run(capsys, *argv):
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


def last_params(fake, tool):
    return fake.requests_of(tool)[-1]


@pytest.fixture(autouse=True)
def fast_job_polling(monkeypatch):
    monkeypatch.setattr(test_group, "JOB_POLL_SECONDS", 0.01)


def hierarchy_page(*nodes, total=None, truncated=False):
    """A `scene.hierarchy` answer: nodes carry name, instanceID, activeSelf, componentTypes, childCount, children."""
    return {"nodes": list(nodes), "total": len(nodes) if total is None else total, "truncated": truncated}


def hnode(name, components=(), active=True, children=(), more=0):
    node = {"name": name, "instanceID": abs(hash(name)) % 100000, "activeSelf": active,
            "componentTypes": ["Transform", *components], "childCount": len(children), "children": list(children)}
    if more:
        node["moreChildren"] = more
    return node


# ---- scene tree -------------------------------------------------------------------------------

def test_scene_tree_indents_children_and_lists_components_without_transforms(fake_project, capsys):
    page = hierarchy_page(hnode("Main Camera", ["Camera"]),
                          hnode("Canvas", ["Canvas", "CanvasScaler"], children=[hnode("PanelGameLoader", ["CanvasGroup"])]))
    fake_project.bridge.respond("scene.hierarchy", page)
    code, out = run(capsys, "scene", "tree", "--depth", "2")
    lines = out.splitlines()
    assert code == 0
    assert "Main Camera [Camera]" in lines
    assert "Canvas [Canvas,CanvasScaler]" in lines
    assert "  PanelGameLoader [CanvasGroup]" in lines
    assert last_params(fake_project.bridge, "scene.hierarchy")["depth"] == 2


def test_scene_tree_is_one_request_whatever_the_depth(fake_project, capsys):
    fake_project.bridge.respond("scene.hierarchy", hierarchy_page(hnode("A", children=[hnode("B")])))
    run(capsys, "scene", "tree", "--depth", "5")
    assert len(fake_project.bridge.requests_of("scene.hierarchy")) == 1


def test_scene_tree_depth_one_shows_roots_only(fake_project, capsys):
    fake_project.bridge.respond("scene.hierarchy", hierarchy_page(hnode("A"), hnode("B")))
    code, out = run(capsys, "scene", "tree", "--depth", "1")
    assert code == 0
    assert not any(line.startswith(" ") for line in out.splitlines())
    assert last_params(fake_project.bridge, "scene.hierarchy")["depth"] == 1


def test_scene_tree_marks_inactive_objects():
    nodes = [{"name": "Hidden", "components": ["Transform", "Light"], "active": False, "children": []}]
    assert formatters.tree(nodes, Context()) == "Hidden [Light] (inactive)"


def test_scene_tree_root_option_is_sent_to_the_bridge(fake_project, capsys):
    fake_project.bridge.respond("scene.hierarchy", hierarchy_page(hnode("Canvas", ["Canvas"], children=[hnode("Panel")])))
    code, out = run(capsys, "scene", "tree", "--root", "Canvas", "--depth", "2")
    assert code == 0
    assert out.splitlines()[:2] == ["Canvas [Canvas]", "  Panel"]
    assert last_params(fake_project.bridge, "scene.hierarchy")["root"] == "Canvas"


def test_scene_tree_root_that_does_not_exist_is_a_failure(fake_project, capsys):
    fake_project.bridge.respond_failure("scene.hierarchy", "GameObject 'Nope' not found.")
    code, out = run(capsys, "scene", "tree", "--root", "Nope")
    assert code == 1
    assert "Nope" in out and "not found" in out


def test_scene_tree_notes_children_left_out_of_a_truncated_page(fake_project, capsys):
    fake_project.bridge.respond("scene.hierarchy", hierarchy_page(hnode("A"), total=8, truncated=True))
    code, out = run(capsys, "scene", "tree", "--depth", "1")
    assert out.splitlines()[-1] == "… +7 more"


# ---- go find ----------------------------------------------------------------------------------

def go_summary(path="Canvas", components=("Canvas",), active=True):
    return {"instanceID": 7, "name": path.split("/")[-1], "path": path, "activeInHierarchy": active,
            "componentTypes": ["Transform", *components]}


def test_go_find_prints_path_components_and_active_state_per_object(fake_project, capsys):
    fake_project.bridge.respond("go.find", {"objects": [go_summary()], "totalCount": 1})
    code, out = run(capsys, "go", "find", "Canvas")
    assert code == 0
    assert out.strip() == "/Canvas [Canvas] active"
    assert last_params(fake_project.bridge, "go.find")["searchMethod"] == "by_name"


def test_go_list_marks_inactive_objects():
    assert formatters.go_list([go_summary(active=False)], Context()).endswith(" inactive")


def test_go_find_without_matches_says_so(fake_project, capsys):
    fake_project.bridge.respond("go.find", {"objects": [], "totalCount": 0})
    code, out = run(capsys, "go", "find", "Nothing")
    assert (code, out.strip()) == (0, "no matches")


def test_go_find_says_how_many_more_matches_the_page_left_out(fake_project, capsys):
    fake_project.bridge.respond("go.find", {"objects": [go_summary()], "totalCount": 4})
    code, out = run(capsys, "go", "find", "Canvas")
    assert out.splitlines()[-1] == "… +3 more (--limit)"


def test_go_find_search_method_and_inactive_flag_reach_the_bridge(fake_project, capsys):
    fake_project.bridge.respond("go.find", {"objects": [], "totalCount": 0})
    run(capsys, "go", "find", "Button", "--by", "component", "--inactive")
    sent = last_params(fake_project.bridge, "go.find")
    assert (sent["searchMethod"], sent["searchTerm"], sent["includeInactive"]) == ("by_component", "Button", True)


# ---- console ----------------------------------------------------------------------------------

def test_console_collapses_identical_messages_into_one_line_with_a_count(fake_project, capsys):
    entry = fixture("console_entries.json")[0]
    fake_project.bridge.respond("console.errors", [entry, entry, entry])
    code, out = run(capsys, "console", "errors")
    assert code == 0
    assert out.strip() == "E System.InvalidOperationException: Insecure connection not allowed ×3"


def test_console_line_ends_with_the_first_file_and_line():
    entries = [{"type": "Error", "message": "boom", "file": "Assets/A.cs", "line": 7},
               {"type": "Error", "message": "boom", "file": "Assets/B.cs", "line": 9},
               {"type": "Warning", "message": "careful", "file": "", "line": 0}]
    assert formatters.console(entries, Context()).splitlines() == ["E boom ×2  Assets/A.cs:7", "W careful"]


def test_console_errors_asks_for_errors_and_warnings_as_json_entries(fake_project, capsys):
    fake_project.bridge.respond("console.errors", [])
    run(capsys, "console", "errors", "--grep", "Firebase", "--count", "5")
    sent = last_params(fake_project.bridge, "console.errors")
    assert sent == {"types": ["error", "warning"], "format": "json", "filterText": "Firebase", "count": 5}


def test_console_clear_sends_the_clear_wire_type(fake_project, capsys):
    fake_project.bridge.respond("console.clear", None, message="Console cleared successfully.")
    code, out = run(capsys, "console", "clear")
    assert (code, out.strip()) == (0, "Console cleared successfully.")
    assert last_params(fake_project.bridge, "console.clear") == {}


def test_console_listing_is_capped_by_limit():
    entries = [{"type": "Error", "message": f"m{i}", "file": "", "line": 0} for i in range(5)]
    lines = formatters.console(entries, Context(limit=2)).splitlines()
    assert lines == ["E m0", "E m1", "… +3 more (--limit)"]


# ---- compile errors and refresh ---------------------------------------------------------------

def test_compile_errors_dedupe_and_print_file_line_code_message():
    text = formatters.compile_errors(fixture("console_compile_errors.json"), Context())
    file = "Assets/MyGame/Feature/Editor/Tests/SkinArtImageTests.cs"
    assert text.splitlines() == [
        "2 errors",
        f"{file}:27 CS0117 'ImageRef' does not contain a definition for 'Banner'",
        f"{file}:43 CS0117 'ImageRef' does not contain a definition for 'Banner'",
    ]


def test_compile_errors_with_nothing_to_report_says_compiled_ok():
    assert formatters.compile_errors([], Context()) == "compiled ok"


def test_compile_errors_show_at_most_twenty_lines():
    entries = [{"type": "Error", "message": f"Assets/A.cs({n},1): error CS0103: nope"} for n in range(1, 26)]
    lines = formatters.compile_errors(entries, Context()).splitlines()
    assert lines[0] == "25 errors"
    assert len(lines) == 1 + 20 + 1 and lines[-1] == "… +5 more"


def editor_state_with(is_compiling):
    state = copy.deepcopy(fixture("editor_state.json"))
    state["compilation"]["is_compiling"] = is_compiling
    return state


def test_refresh_wait_prints_compiled_ok_once_the_editor_stays_idle(fake_project, capsys):
    bridge = fake_project.bridge
    bridge.respond("refresh", {"refresh_triggered": True, "resulting_state": "compiling"})
    bridge.respond_sequence("status", [success(editor_state_with(True)), success(editor_state_with(False))])
    bridge.respond("console", [])
    code, out = run(capsys, "refresh", "--wait")
    assert (code, out.strip()) == (0, "compiled ok")
    assert len(bridge.requests_of("status")) >= refresh_group.READY_POLLS_REQUIRED + 1


def test_refresh_wait_prints_errors_and_exits_6_when_compilation_failed(fake_project, capsys):
    bridge = fake_project.bridge
    bridge.respond("refresh", {"resulting_state": "idle"})
    bridge.respond("status", editor_state_with(False))
    bridge.respond("console", fixture("console_compile_errors.json"))
    code, out = run(capsys, "refresh", "--wait")
    assert code == 6
    assert out.splitlines()[0] == "2 errors"


def test_refresh_wait_reads_compile_errors_through_the_own_console_wire_type(fake_project, capsys):
    bridge = fake_project.bridge
    bridge.respond("refresh", {"resulting_state": "idle"})
    bridge.respond("status", editor_state_with(False))
    bridge.respond("console", [])
    run(capsys, "refresh", "--wait")
    assert last_params(bridge, "console") == {"types": ["error"], "format": "json", "filterText": "error CS"}
    assert bridge.requests_of("read_console") == [] and bridge.requests_of("get_editor_state") == []


def test_refresh_without_wait_returns_right_after_requesting(fake_project, capsys):
    fake_project.bridge.respond("refresh", {"resulting_state": "compiling"})
    code, out = run(capsys, "refresh", "--compile", "request")
    assert (code, out.strip()) == (0, "refresh requested (compiling)")
    assert fake_project.bridge.requests_of("status") == []
    assert last_params(fake_project.bridge, "refresh") == {"compile": "request"}


def test_refresh_wait_times_out_with_exit_4_when_the_editor_never_goes_idle(fake_project, capsys):
    bridge = fake_project.bridge
    bridge.respond("refresh", {"resulting_state": "compiling"})
    bridge.respond("status", editor_state_with(True))
    code, out = run(capsys, "refresh", "--wait", "--timeout", "0.3")
    assert code == 4
    assert out.startswith("error: Unity still compiling")


def test_refresh_wait_rides_out_a_domain_reload_in_the_middle(fake_project, capsys):
    bridge = fake_project.bridge
    bridge.respond("status", editor_state_with(False))
    bridge.respond("console", [])

    def start_compiling(params):
        bridge.reset_next_requests(1)  # the first status dies like a reload dropping the socket
        return success({"resulting_state": "compiling"})
    bridge.respond_with("refresh", start_compiling)
    bridge.write_discovery(reloading=True)
    bridge.end_reload(after=0.1)
    code, out = run(capsys, "refresh", "--wait")
    assert (code, out.strip()) == (0, "compiled ok")


# ---- editor state -----------------------------------------------------------------------------

def test_editor_state_names_play_compiling_and_the_active_scene():
    assert formatters.editor_state(fixture("editor_state.json"), Context()) == \
        "ready 2022.3.62f3 play=yes compiling=no scene=SplashScreen"


def test_editor_state_reports_busy_while_assets_import():
    state = copy.deepcopy(fixture("editor_state.json"))
    state["assets"]["is_updating"] = True
    assert formatters.editor_state(state, Context()).startswith("busy ")


# ---- test run ---------------------------------------------------------------------------------

def failing_job(failures):
    job = copy.deepcopy(fixture("test_job_passed.json"))
    job["result"]["summary"].update(passed=job["result"]["summary"]["total"] - len(failures), failed=len(failures))
    job["result"]["results"] = [{"name": name, "fullName": f"Suite.{name}", "state": "Failed",
                                 "durationSeconds": 0.01, "message": f"{message}\nsecond line", "stackTrace": "..."}
                                for name, message in failures]
    return job


def job_reply(job):
    """test.job's answer: the job, still `pending` (poll test.job again) while it runs."""
    reply = success(job, "Test job status retrieved.")
    if job.get("status") == "running":
        reply["result"]["pending"] = {"job_id": job["job_id"], "poll": "test.job", "interval_s": 1.0}
    return reply


def script_test_run(bridge, *job_states):
    started = fixture("run_tests_started.json")
    run_reply = success(started, "Test job started.")
    run_reply["result"]["pending"] = {"job_id": started["job_id"], "poll": "test.job", "interval_s": 1.0}
    bridge.respond_with("test.run", lambda params: run_reply)
    bridge.respond_sequence("test.job", [job_reply(state) for state in job_states])


def test_test_run_follows_the_job_through_test_job_polls(fake_project, capsys, monkeypatch):
    monkeypatch.setattr(test_group, "JOB_POLL_SECONDS", 0.0)
    script_test_run(fake_project.bridge, fixture("test_job_running.json"), fixture("test_job_passed.json"))
    code, _ = run(capsys, "test", "run")
    job_id = fixture("run_tests_started.json")["job_id"]
    assert code == 0
    assert fake_project.bridge.requests_of("test.job") == [{"job_id": job_id, "includeFailedTests": True}] * 2
    assert fake_project.bridge.requests_of("run_tests") == [] and fake_project.bridge.requests_of("get_test_job") == []


def test_test_run_prints_the_summary_line_and_exits_0_when_everything_passes(fake_project, capsys):
    script_test_run(fake_project.bridge, fixture("test_job_running.json"), fixture("test_job_passed.json"))
    code, out = run(capsys, "test", "run", "--group", "StarPass")
    assert (code, out.strip()) == (0, "StarPass: 118 pass / 0 fail / 0 skip (3.4s)")


def run_with_leaves(bridge, passed, skipped, leaves):
    job = fixture("test_job_passed.json")
    job["result"]["summary"].update(passed=passed, skipped=skipped, total=passed + skipped + len(leaves))
    job["result"]["results"] = leaves
    script_test_run(bridge, job)


def test_test_run_counts_inconclusive_tests_and_does_not_report_them_as_failures(fake_project, capsys):
    leaves = [{"fullName": f"Pb.Test{i}", "state": "Inconclusive", "message": "package absent"} for i in range(3)]
    leaves.append({"fullName": "A.Slow", "state": "Skipped:Ignored", "message": "later"})
    run_with_leaves(fake_project.bridge, passed=10, skipped=1, leaves=leaves)
    code, out = run(capsys, "test", "run", "--group", "Ucli")
    assert code == 0
    assert out.splitlines() == ["Ucli: 10 pass / 0 fail / 1 skip / 3 inconclusive (3.4s)"]


def test_test_run_leaves_the_summary_line_alone_when_nothing_was_inconclusive(fake_project, capsys):
    run_with_leaves(fake_project.bridge, passed=10, skipped=1, leaves=[])
    assert run(capsys, "test", "run", "--group", "Ucli")[1].strip() == "Ucli: 10 pass / 0 fail / 1 skip (3.4s)"


def test_test_run_lists_failing_tests_with_their_first_message_line_and_exits_5(fake_project, capsys):
    script_test_run(fake_project.bridge, failing_job([("Adds", "Expected 4 but was 5")]))
    code, out = run(capsys, "test", "run", "--group", "Suite")
    assert code == 5
    assert out.splitlines() == ["Suite: 117 pass / 1 fail / 0 skip (3.4s)", "FAIL Suite.Adds: Expected 4 but was 5"]


def test_test_run_sends_mode_filters_and_asks_for_failed_test_details(fake_project, capsys):
    script_test_run(fake_project.bridge, fixture("test_job_passed.json"))
    run(capsys, "test", "run", "--mode", "PlayMode", "--group", "A,B", "--filter", "X.Y")
    assert last_params(fake_project.bridge, "test.run") == {
        "mode": "PlayMode", "groupNames": ["A", "B"], "testNames": ["X.Y"], "includeFailedTests": True}


def test_test_run_without_a_group_labels_the_summary_with_the_mode(fake_project, capsys):
    script_test_run(fake_project.bridge, fixture("test_job_passed.json"))
    code, out = run(capsys, "test", "run")
    assert out.startswith("EditMode: 118 pass")


def test_test_run_timeout_prints_the_job_id_so_it_can_be_resumed(fake_project, capsys):
    script_test_run(fake_project.bridge, fixture("test_job_running.json"))
    code, out = run(capsys, "test", "run", "--timeout", "0.2")
    job_id = fixture("run_tests_started.json")["job_id"]
    assert code == 4
    assert f"ucli test job {job_id}" in out


def test_test_job_resumes_a_job_by_id(fake_project, capsys):
    script_test_run(fake_project.bridge, fixture("test_job_passed.json"))
    code, out = run(capsys, "test", "job", "abc123")
    assert code == 0 and out.startswith("EditMode: 118 pass")
    assert last_params(fake_project.bridge, "test.job")["job_id"] == "abc123"


def test_test_run_that_cannot_start_reports_the_editor_error_with_exit_1(fake_project, capsys):
    failed = {"job_id": "j", "status": "failed", "mode": "EditMode", "result": None,
              "error": "Cannot start a test run while the Editor is in or entering Play Mode."}
    script_test_run(fake_project.bridge, failed)
    code, out = run(capsys, "test", "run")
    assert code == 1
    assert out.strip() == "error: test job j failed: Cannot start a test run while the Editor is in or entering Play Mode."


# ---- exec -------------------------------------------------------------------------------------

def test_exec_wraps_a_single_expression_and_prints_only_the_value(fake_project, capsys):
    fake_project.bridge.respond("exec", fixture("exec_ok.json"))
    code, out = run(capsys, "exec", "1+1")
    assert (code, out) == (0, "2\n")
    assert last_params(fake_project.bridge, "exec") == {"code": "return 1+1;", "safety_checks": True}


def test_exec_passes_a_statement_body_through_unchanged(fake_project, capsys):
    fake_project.bridge.respond("exec", {"result": "x", "compiler": "codedom"})
    run(capsys, "exec", "var a = 1; return a;")
    assert last_params(fake_project.bridge, "exec")["code"] == "var a = 1; return a;"


def test_exec_unsafe_turns_the_safety_check_off(fake_project, capsys):
    fake_project.bridge.respond("exec", {"result": 1})
    run(capsys, "exec", "1", "--unsafe")
    assert last_params(fake_project.bridge, "exec")["safety_checks"] is False


def test_exec_prints_compile_errors_as_line_number_messages(fake_project, capsys):
    fake_project.bridge.respond_failure("exec", "Compilation failed", fixture("exec_compile_error.json"))
    code, out = run(capsys, "exec", "foo bar")
    assert code == 1
    assert out.splitlines() == ["error: Compilation failed", "L1: Unexpected symbol `bar'"]


def test_exec_reads_the_body_from_a_file(fake_project, capsys, tmp_path):
    body = tmp_path / "probe.cs"
    body.write_text("return 40 + 2;", encoding="utf-8")
    fake_project.bridge.respond("exec", {"result": 42})
    code, out = run(capsys, "exec", "-f", str(body))
    assert (code, out) == (0, "42\n")
    assert last_params(fake_project.bridge, "exec")["code"] == "return 40 + 2;"


def test_exec_with_no_code_is_a_usage_error(fake_project, capsys):
    code, out = run(capsys, "exec")
    assert code == 2 and out.startswith("error: no code given")


def test_exec_returning_nothing_prints_nothing(fake_project, capsys):
    fake_project.bridge.respond("exec", {"result": None, "compiler": "codedom"})
    code, out = run(capsys, "exec", "Debug.Log(1);")
    assert (code, out) == (0, "")


# ---- spec -> params mapping, one representative action per group ------------------------------

MAPPING_CASES = [
    (["editor", "play"], "editor.play", {}),
    (["editor", "tool", "Move"], "editor.tool", {"toolName": "Move"}),
    (["editor", "state"], "editor.state", {}),
    (["tag", "add", "Boss"], "tag.add", {"tagName": "Boss"}),
    (["layer", "remove", "Fog"], "layer.remove", {"layerName": "Fog"}),
    (["editor", "undo"], "editor.undo", {}),
    (["editor", "selection"], "editor.selection", {}),
    (["scene", "active"], "scene.active", {}),
    (["scene", "save"], "scene.save", {}),
    (["tag", "list"], "tag.list", {}),
    (["layer", "add", "Fog"], "layer.add", {"layerName": "Fog"}),
    (["go", "components", "42"], "go.components", {"id": 42}),
    (["menu", "run", "Assets/Refresh"], "menu.run", {"menu_path": "Assets/Refresh"}),
    (["menu", "list", "--search", "Edit", "--refresh"], "menu.list", {"search": "Edit", "refresh": True}),
    (["scene", "load", "Assets/Scenes/A.unity"], "scene.load", {"path": "Assets/Scenes/A.unity"}),
    (["go", "get", "42"], "go.get", {"id": 42}),
    (["go", "modify", "Canvas", "--active", "false", "--position", "[1,2,3]", "--set", "Image.color.a=0.5"],
     "go.modify", {"target": "Canvas", "setActive": False, "position": [1, 2, 3],
                           "componentProperties": {"Image": {"color": {"a": 0.5}}}}),
    (["comp", "set", "Player", "Rigidbody", "--set", "mass=3", "--set", "useGravity=false"],
     "comp.set", {"target": "Player", "componentType": "Rigidbody",
                           "properties": {"mass": 3, "useGravity": False}}),
    (["prefab", "close", "--save"], "prefab.close", {"saveBeforeClose": True}),
    (["prefab", "create", "Door", "Assets/Door.prefab", "--overwrite", "--unlink", "--inactive"], "prefab.create",
     {"target": "Door", "prefabPath": "Assets/Door.prefab", "allowOverwrite": True, "unlinkIfInstance": True,
      "searchInactive": True}),
    (["prefab", "info", "Assets/Door.prefab"], "prefab.info", {"prefabPath": "Assets/Door.prefab"}),
    (["prefab", "stage"], "prefab.stage", {}),
    (["asset", "search", "Hero", "--type", "Prefab", "--path", "Assets/Art"], "asset.search",
     {"searchPattern": "Hero", "filterType": "Prefab", "path": "Assets/Art"}),
    (["asset", "create", "Assets/M.mat", "Material", "--set", "color=[1,0,0,1]"], "asset.create",
     {"path": "Assets/M.mat", "assetType": "Material", "properties": {"color": [1, 0, 0, 1]}}),
    (["asset", "move", "Assets/A.mat", "Assets/B.mat"], "asset.move", {"path": "Assets/A.mat", "destination": "Assets/B.mat"}),
    (["asset", "folder", "Assets/New"], "asset.folder", {"path": "Assets/New"}),
    (["script", "read", "Foo", "--path", "Scripts"], "script.read", {"name": "Foo", "path": "Scripts"}),
    (["script", "create", "Foo", "--script-type", "MonoBehaviour", "--namespace", "Game"], "script.create",
     {"name": "Foo", "scriptType": "MonoBehaviour", "namespace": "Game"}),
    (["script", "sha", "Foo"], "script.sha", {"name": "Foo"}),
    (["script", "validate", "Foo", "--level", "basic"], "script.validate", {"name": "Foo", "level": "basic"}),
    (["test", "list", "--mode", "EditMode", "--filter", "Star"], "test.list", {"mode": "EditMode", "filter": "Star"}),
    (["test", "list", "--page-size", "5", "--cursor", "10"], "test.list", {"page_size": 5, "cursor": 10}),
]


@pytest.mark.parametrize("argv, tool, expected", MAPPING_CASES, ids=lambda value: value[0] if isinstance(value, list) else None)
def test_spec_maps_arguments_to_the_exact_tool_parameters(fake_project, capsys, argv, tool, expected):
    fake_project.bridge.respond(tool, {"ok": True})
    code, _ = run(capsys, *argv)
    assert code == 0
    assert last_params(fake_project.bridge, tool) == expected


def test_every_editor_group_word_is_listed_by_help(capsys):
    code, out = run(capsys, "help")
    words = {line.split()[0] for line in out.splitlines()}
    expected = {"editor", "tag", "layer", "menu", "refresh", "console", "scene", "go", "comp", "prefab", "asset",
                "script", "test", "exec"}
    assert expected <= words


def test_help_for_a_group_lists_its_actions_with_their_arguments(capsys):
    code, out = run(capsys, "help", "go")
    assert "go find <term> [--by X] [--inactive]" in out
    assert "go modify <target>" in out


def test_set_option_rejects_a_pair_without_equals(fake_project, capsys):
    code, out = run(capsys, "comp", "set", "P", "Rigidbody", "--set", "mass")
    assert code == 2
    assert "--set: expected key=value" in out


# ---- console --new ----------------------------------------------------------------------------

def console_page(count, *messages):
    entries = [{"i": i, "type": kind, "msg": text, "file": "", "line": 0} for i, (kind, text) in enumerate(messages)]
    return {"count": count, "entries": entries}


def reads_of(fake):
    return fake.requests_of("console.read")


def test_console_new_prints_the_entries_added_since_the_previous_call(fake_project, capsys):
    fake_project.bridge.respond_sequence("console.read", [
        success(console_page(2, ("error", "first"), ("warning", "second"))),
        success(console_page(3, ("error", "third")))])
    _, first = run(capsys, "console", "--new")
    _, second = run(capsys, "console", "--new")
    assert first.splitlines() == ["E first", "W second"]
    assert second.strip() == "E third"
    assert [r["from"] for r in reads_of(fake_project.bridge)] == [0, 2]


def test_console_new_prints_nothing_new_when_the_console_did_not_grow(fake_project, capsys):
    fake_project.bridge.respond_sequence("console.read", [success(console_page(1, ("error", "once"))),
                                                           success(console_page(1))])
    run(capsys, "console", "--new")
    code, out = run(capsys, "console", "--new")
    assert (code, out.strip()) == (0, "no new entries")


def test_console_new_rereads_from_the_start_when_the_console_was_cleared(fake_project, capsys):
    fake_project.bridge.respond_sequence("console.read", [
        success(console_page(5, ("error", "old"))), success(console_page(1)),
        success(console_page(1, ("error", "after clear")))])
    run(capsys, "console", "--new")
    _, out = run(capsys, "console", "--new")
    assert out.splitlines() == ["(console was cleared)", "E after clear"]
    assert [r["from"] for r in reads_of(fake_project.bridge)] == [0, 5, 0]


def test_console_new_after_a_clear_continues_from_the_new_count(fake_project, capsys):
    fake_project.bridge.respond_sequence("console.read", [
        success(console_page(5)), success(console_page(1)), success(console_page(1)), success(console_page(2))])
    for _ in range(3):
        run(capsys, "console", "--new")
    assert [r["from"] for r in reads_of(fake_project.bridge)] == [0, 5, 0, 1]


def test_console_new_sends_type_and_grep_and_dedupes_repeats(fake_project, capsys):
    fake_project.bridge.respond("console.read", console_page(
        2, ("error", "same"), ("error", "same")))
    _, out = run(capsys, "console", "--new", "--type", "error,warning", "--grep", "sam.")
    sent = last_params(fake_project.bridge, "console.read")
    assert (sent["types"], sent["grep"]) == (["error", "warning"], "sam.")
    assert out.strip() == "E same ×2"


def test_console_new_defaults_to_the_subcommands_types(fake_project, capsys):
    fake_project.bridge.respond("console.read", console_page(0))
    run(capsys, "console", "all", "--new")
    assert last_params(fake_project.bridge, "console.read")["types"] == ["all"]


def test_console_new_cursors_are_kept_per_project(fake_project, capsys, state_home):
    fake_project.bridge.respond("console.read", console_page(4))
    run(capsys, "console", "--new")
    saved = sorted(p.name for p in state_home.glob("console_cursor_*.json"))
    assert saved == [f"console_cursor_{fake_project.hash}.json"]


def test_console_without_new_reads_through_the_console_wire_type(fake_project, capsys):
    fake_project.bridge.respond("console", [])
    run(capsys, "console", "--type", "log")
    assert last_params(fake_project.bridge, "console")["types"] == ["log"]
    assert fake_project.bridge.requests_of("console.read") == []


# ---- assets / prefab / missing mappings ---------------------------------------------------------

def test_asset_deps_sends_the_path_and_recursive_flag(fake_project, capsys):
    fake_project.bridge.respond("asset.deps", {"total": 2, "items": ["Assets/a.mat", "Assets/b.png"]})
    _, out = run(capsys, "asset", "deps", "Assets/x.prefab", "--recursive")
    assert last_params(fake_project.bridge, "asset.deps") == {"path": "Assets/x.prefab", "recursive": True}
    assert out.splitlines() == ["Assets/a.mat", "Assets/b.png"]


def test_asset_refs_sends_the_in_filter(fake_project, capsys):
    fake_project.bridge.respond("asset.refs", {"total": 1, "items": ["Assets/p.prefab x2"]})
    _, out = run(capsys, "asset", "refs", "Assets/a.mat", "--in", "t:Prefab|t:Scene")
    assert last_params(fake_project.bridge, "asset.refs") == {"path": "Assets/a.mat", "in": "t:Prefab|t:Scene"}
    assert out.strip() == "Assets/p.prefab x2"


def test_asset_refs_with_no_hits_says_none(fake_project, capsys):
    fake_project.bridge.respond("asset.refs", {"total": 0, "items": []})
    _, out = run(capsys, "asset", "refs", "Assets/a.mat")
    assert out.strip() == "none"


def test_item_list_reports_how_many_the_tool_cut_off(fake_project, capsys):
    fake_project.bridge.respond("asset.refs", {"total": 5, "items": ["a", "b"]})
    _, out = run(capsys, "asset", "refs", "Assets/a.mat")
    assert out.splitlines() == ["a", "b", "… +3 more (--limit)"]


@pytest.mark.parametrize("action", ["overrides", "apply", "revert"])
def test_prefab_instance_actions_send_the_object_path(fake_project, capsys, action):
    fake_project.bridge.respond(f"prefab.{action}", {"total": 0, "items": []}, message="done")
    run(capsys, "prefab", action, "/Level/Door")
    assert last_params(fake_project.bridge, f"prefab.{action}") == {"path": "/Level/Door"}


def test_prefab_apply_prints_the_tools_message(fake_project, capsys):
    fake_project.bridge.respond("prefab.apply", None, message="applied /Door to Assets/Door.prefab")
    _, out = run(capsys, "prefab", "apply", "/Door")
    assert out.strip() == "applied /Door to Assets/Door.prefab"


def test_missing_scans_the_scene_by_default(fake_project, capsys):
    fake_project.bridge.respond("missing", {"total": 1, "items": ["/Door (missing script)"]})
    _, out = run(capsys, "missing")
    assert last_params(fake_project.bridge, "missing") == {"scope": "scene"}
    assert out.strip() == "/Door (missing script)"


def test_missing_prefabs_scans_the_given_folder(fake_project, capsys):
    fake_project.bridge.respond("missing", {"total": 0, "items": []})
    run(capsys, "missing", "--prefabs", "Assets/Prefabs")
    assert last_params(fake_project.bridge, "missing") == {"scope": "prefabs", "path": "Assets/Prefabs"}


# ---- test run: a job whose assertions failed (real Editor package payload shape) ---------------

def test_test_run_whose_assertions_failed_prints_the_summary_and_failing_names_with_exit_5(fake_project, capsys):
    """The Editor package ends such a job as status=failed, error=null, result=null (TestJobManager.ToSerializable
    only emits `result` for succeeded jobs); the names live in progress.failures_so_far. This used to print
    `test job ... failed: unknown error`."""
    script_test_run(fake_project.bridge, fixture("test_job_failed_assertions.json"))
    code, out = run(capsys, "test", "run", "--group", "Sample")
    assert code == 5
    assert out.splitlines() == ["Sample: 116 pass / 2 fail (3.5s)",
                                "FAIL Sample.MathTests.Subtracts: Expected: 1",
                                "FAIL Sample.MathTests.Divides: Expected: True"]


def test_a_failed_job_with_an_error_text_still_exits_1_with_that_error(fake_project, capsys):
    job = {**fixture("test_job_failed_assertions.json"), "error": "Job orphaned after domain reload"}
    script_test_run(fake_project.bridge, job)
    code, out = run(capsys, "test", "job", "x")
    assert (code, out.strip()) == (1, "error: test job f1a11ed0000000000000000000000001 failed: Job orphaned after domain reload")


def test_a_failed_job_with_more_failures_than_the_package_records_says_so(fake_project, capsys):
    job = fixture("test_job_failed_assertions.json")
    job["progress"]["failures_capped"] = True
    script_test_run(fake_project.bridge, job)
    code, out = run(capsys, "test", "job", "x")
    assert code == 5 and out.splitlines()[0] == "EditMode: 2+ fail / 118 run (3.5s)"


def test_test_filter_with_a_bare_name_becomes_a_regex_over_group_names(fake_project, capsys):
    import re
    script_test_run(fake_project.bridge, fixture("test_job_passed.json"))
    run(capsys, "test", "run", "--filter", "Adds,Sample.MathTests.Subtracts", "--group", "StarPass")
    sent = last_params(fake_project.bridge, "test.run")
    assert sent["testNames"] == ["Sample.MathTests.Subtracts"]
    assert sent["groupNames"][0] == "StarPass" and len(sent["groupNames"]) == 2
    bare = re.compile(sent["groupNames"][1])
    assert bare.search("Sample.MathTests.Adds") and bare.search("Adds.Case(1)") and bare.search("Sample.Adds.Works")
    assert not bare.search("Sample.MathTests.AddsMore") and not bare.search("Sample.XAdds.Works")


def test_test_filter_with_only_bare_names_sends_no_test_names(fake_project, capsys):
    script_test_run(fake_project.bridge, fixture("test_job_passed.json"))
    run(capsys, "test", "run", "--filter", "MathTests")
    sent = last_params(fake_project.bridge, "test.run")
    assert "testNames" not in sent and len(sent["groupNames"]) == 1


def test_test_clear_asks_the_bridge_to_end_an_abandoned_job(fake_project, capsys):
    fake_project.bridge.respond("test.clear", {"job_id": "abc", "status": "failed"}, "Cleared test job abc.")
    code, out = run(capsys, "test", "clear")
    assert code == 0 and "job_id: abc" in out
    assert fake_project.bridge.requests_of("test.clear") == [{}]
