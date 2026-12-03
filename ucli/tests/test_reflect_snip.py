"""Slice 4: get / set / dump / find / invoke (bridge tool ucli_reflect) and the snip group, against FakeBridge."""
import pytest

from tests.fakes import success, tool_failure
from ucli import cli, snippets
from ucli.context import UcliError


def run(capsys, *argv):
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


def last_params(fake, tool="ucli_reflect"):
    return fake.requests_of(tool)[-1]


# ---- reflect ops: spec -> params ----------------------------------------------------------------

def test_get_sends_the_expression_and_prints_the_value(fake_project, capsys):
    fake_project.bridge.respond("ucli_reflect", {"value": "2022.3.62f3"})
    code, out = run(capsys, "get", "T:UnityEngine.Application.unityVersion")
    assert code == 0
    assert out.strip() == "2022.3.62f3"
    assert last_params(fake_project.bridge) == {"action": "get", "expr": "T:UnityEngine.Application.unityVersion"}


def test_set_sends_the_value_as_text_and_prints_the_value_read_back(fake_project, capsys):
    fake_project.bridge.respond("ucli_reflect", {"value": "(1,2,3)"})
    code, out = run(capsys, "set", "G:/Cube.transform.position", "(1,2,3)")
    assert code == 0
    assert out.strip() == "(1,2,3)"
    assert last_params(fake_project.bridge) == {
        "action": "set", "expr": "G:/Cube.transform.position", "value": "(1,2,3)"}


def test_set_keeps_a_numeric_value_as_the_text_the_user_typed(fake_project, capsys):
    fake_project.bridge.respond("ucli_reflect", {"value": "5"})
    run(capsys, "set", "S:Foo.health", "5")
    assert last_params(fake_project.bridge)["value"] == "5"


def test_dump_sends_the_depth_and_prints_the_text_verbatim(fake_project, capsys):
    fake_project.bridge.respond("ucli_reflect", {"text": "Screen (static)\n  width: 1080"})
    code, out = run(capsys, "dump", "T:UnityEngine.Screen", "--depth", "3")
    assert code == 0
    assert out == "Screen (static)\n  width: 1080\n"
    assert last_params(fake_project.bridge) == {"action": "dump", "expr": "T:UnityEngine.Screen", "depth": 3}


def test_invoke_sends_the_call_expression_and_prints_the_returned_value(fake_project, capsys):
    fake_project.bridge.respond("ucli_reflect", {"value": "5"})
    code, out = run(capsys, "invoke", "S:Foo.Add(2,3)")
    assert out.strip() == "5"
    assert last_params(fake_project.bridge) == {"action": "invoke", "expr": "S:Foo.Add(2,3)"}


def test_invoke_of_a_void_method_prints_ok(fake_project, capsys):
    fake_project.bridge.respond("ucli_reflect", None)
    code, out = run(capsys, "invoke", "S:Foo.Ping()")
    assert code == 0
    assert out.strip() == "ok"


def test_a_failed_reflection_prints_one_error_line_and_exits_1(fake_project, capsys):
    fake_project.bridge.respond_failure("ucli_reflect", "null at .other (cannot read .health)")
    code, out = run(capsys, "get", "S:Foo.other.health")
    assert code == 1
    assert out.strip() == "error: null at .other (cannot read .health)"


# ---- find -----------------------------------------------------------------------------------------

def test_find_prints_one_line_per_hit_and_sends_the_default_limit(fake_project, capsys):
    fake_project.bridge.respond("ucli_reflect", {"total": 2, "items": ["/A (Button)", "/B (Button)"]})
    code, out = run(capsys, "find", "Button")
    assert out.splitlines() == ["/A (Button)", "/B (Button)"]
    assert last_params(fake_project.bridge) == {"action": "find", "expr": "Button", "limit": 50}


def test_find_forwards_the_global_limit_and_reports_how_many_were_cut(fake_project, capsys):
    fake_project.bridge.respond("ucli_reflect", {"total": 7, "items": ["/A (Button)", "/B (Button)"]})
    code, out = run(capsys, "find", "Button", "--limit", "2")
    assert last_params(fake_project.bridge)["limit"] == 2
    assert out.splitlines()[-1] == "… +5 more (--limit)"


def test_find_with_no_hits_says_so(fake_project, capsys):
    fake_project.bridge.respond("ucli_reflect", {"total": 0, "items": []})
    code, out = run(capsys, "find", "Nothing")
    assert out.strip() == "no matches"


# ---- batch ------------------------------------------------------------------------------------------

def test_batch_sends_consecutive_reflect_lines_as_one_batch_execute(fake_project, capsys, monkeypatch):
    fake_project.bridge.respond("batch_execute", {"results": [
        {"tool": "ucli_reflect", "callSucceeded": True, "result": success({"value": "1"})["result"]},
        {"tool": "ucli_reflect", "callSucceeded": True, "result": success({"value": "2"})["result"]}]})
    monkeypatch.setattr("sys.stdin", __import__("io").StringIO("get S:A.x\nget S:A.y\n"))
    code, out = run(capsys, "batch")
    assert len(fake_project.bridge.requests_of("batch_execute")) == 1
    assert "[1] 1" in out and "[2] 2" in out


# ---- snippets: storage ------------------------------------------------------------------------------

@pytest.fixture
def project_root(tmp_path):
    root = tmp_path / "Game"
    root.mkdir()
    return root


def test_a_project_snippet_shadows_a_user_snippet_of_the_same_name(state_home, project_root):
    snippets.save("who", "return \"user\";", "user", project_root)
    snippets.save("who", "return \"project\";", "project", project_root)
    assert snippets.load("who", project_root) == "return \"project\";"
    listed = {s.name: s.scope for s in snippets.list_snippets(project_root)}
    assert listed == {"who": "project"}


def test_a_user_snippet_is_visible_from_any_project(state_home, project_root):
    snippets.save("shared", "return 1;", "user", project_root)
    assert snippets.load("shared", None) == "return 1;"


def test_loading_a_missing_snippet_names_it_and_points_at_snip_ls(state_home, project_root):
    with pytest.raises(UcliError, match="no snippet 'ghost'"):
        snippets.load("ghost", project_root)


def test_saving_rejects_a_name_that_would_escape_the_snippet_folder(state_home, project_root):
    with pytest.raises(UcliError, match="snippet name"):
        snippets.save("../evil", "x", "user", project_root)


def test_render_replaces_every_placeholder_occurrence(state_home):
    assert snippets.render("{{n}} + {{ n }} + {{m}}", {"n": 2, "m": "x"}) == "2 + 2 + x"


def test_render_lists_the_variables_that_were_not_supplied(state_home):
    with pytest.raises(UcliError, match="needs: a, b"):
        snippets.render("{{a}} {{b}} {{c}}", {"c": 1})


def test_render_writes_booleans_as_json_literals(state_home):
    assert snippets.render("{{flag}}", {"flag": True}) == "true"


def test_remove_deletes_the_project_copy_before_the_user_copy(state_home, project_root):
    snippets.save("who", "u", "user", project_root)
    snippets.save("who", "p", "project", project_root)
    snippets.remove("who", project_root)
    assert snippets.load("who", project_root) == "u"


# ---- snippets: commands -----------------------------------------------------------------------------

def test_snip_save_from_code_then_ls_shows_name_and_scope(fake_project, capsys):
    code, out = run(capsys, "snip", "save", "hello", "--code", "return 1;")
    assert code == 0
    assert out.strip() == "saved hello (project)"
    assert (fake_project.root / ".ucli" / "snippets" / "hello.cs").read_text(encoding="utf-8") == "return 1;"
    code, out = run(capsys, "snip", "ls")
    assert out.strip() == "hello [project]"


def test_snip_save_with_user_flag_writes_to_the_user_folder(fake_project, capsys, state_home):
    run(capsys, "snip", "save", "mine", "--code", "return 2;", "--user")
    assert (state_home / "snippets" / "mine.cs").exists()


def test_snip_save_from_a_file(fake_project, capsys, tmp_path):
    body = tmp_path / "body.cs"
    body.write_text("return 3;", encoding="utf-8")
    run(capsys, "snip", "save", "fromfile", "-f", str(body))
    assert snippets.load("fromfile", fake_project.root) == "return 3;"


def test_snip_save_needs_exactly_one_source_of_code(fake_project, capsys):
    code, out = run(capsys, "snip", "save", "nothing")
    assert code == 2
    assert out.startswith("error:")


def test_snip_run_substitutes_variables_then_executes_through_exec(fake_project, capsys):
    snippets.save("add", "{{a}} + {{b}}", "project", fake_project.root)
    fake_project.bridge.respond("execute_code", {"result": 5})
    code, out = run(capsys, "snip", "run", "add", "a=2", "b=3")
    assert code == 0
    assert out.strip() == "5"
    assert last_params(fake_project.bridge, "execute_code")["code"] == "return 2 + 3;"


def test_snip_run_fails_before_calling_the_bridge_when_a_variable_is_missing(fake_project, capsys):
    snippets.save("add", "{{a}} + {{b}}", "project", fake_project.root)
    code, out = run(capsys, "snip", "run", "add", "a=2")
    assert code == 2
    assert "needs: b" in out
    assert fake_project.bridge.requests_of("execute_code") == []


def test_snip_rm_removes_the_snippet(fake_project, capsys):
    snippets.save("gone", "x", "project", fake_project.root)
    code, out = run(capsys, "snip", "rm", "gone")
    assert code == 0
    assert out.strip() == "removed gone"
    code, out = run(capsys, "snip", "ls")
    assert out.strip() == "no snippets"
