"""go match / comp ensure: the generated C# goes out as one `exec` request; its JSON reply is printed."""
import json

from ucli import cli
from ucli.scenebulk import cs_string, ensure_code, glob_regex, match_code


def run(capsys, *argv):
    code = cli.main(list(argv))
    return code, capsys.readouterr()


def exec_code(fake):
    return fake.requests_of("exec")[-1]["code"]


# ---- helpers -------------------------------------------------------------------------------------

def test_glob_is_anchored_case_sensitive_and_escapes_everything_else():
    assert glob_regex("Enemy_*") == "^Enemy_.*$"
    assert glob_regex("a?c") == "^a.c$"
    assert glob_regex("x.(1)") == r"^x\.\(1\)$"


def test_cs_string_is_a_verbatim_literal_with_doubled_quotes():
    assert cs_string('say "hi" \\ there') == '@"say ""hi"" \\ there"'


def test_generated_code_carries_scene_pattern_and_flags():
    code = match_code("Btn_*", "Assets/UI.unity", True, "Button", "Image")
    assert '@"Assets/UI.unity"' in code and '@"^Btn_.*$"' in code
    assert "bool includeInactive = true;" in code
    assert 'var has = @"Button"; var missing = @"Image";' in code
    code = ensure_code("BoxCollider", "E*", None, False, {"isTrigger": True, "size": [1, 2, 1]}, True)
    assert 'var setNames = new string[] { @"isTrigger", @"size" };' in code
    assert 'var setValues = new string[] { @"true", @"[1, 2, 1]" };' in code
    assert "bool save = true;" in code and "bool includeInactive = false;" in code


# ---- go match ------------------------------------------------------------------------------------

def test_go_match_prints_one_line_per_object_without_boring_components(fake_project, capsys):
    rows = [{"path": "Canvas/Btn_Help", "componentTypes": ["RectTransform", "Button"], "activeInHierarchy": True},
            {"path": "Canvas/Btn_Mute", "componentTypes": ["RectTransform", "Button"], "activeInHierarchy": False}]
    fake_project.bridge.respond("exec", {"result": json.dumps(rows)})
    code, out = run(capsys, "go", "match", "Btn_*", "--scene", "Assets/UI.unity", "--inactive",
                    "--has", "Button", "--missing", "Image")
    assert code == 0
    assert out.out.splitlines() == ["/Canvas/Btn_Help [Button] active", "/Canvas/Btn_Mute [Button] inactive"]
    assert fake_project.bridge.requests_of("exec")[-1]["safety_checks"] is True
    assert '@"^Btn_.*$"' in exec_code(fake_project.bridge)


def test_go_match_with_nothing_found_says_so(fake_project, capsys):
    fake_project.bridge.respond("exec", {"result": "[]"})
    code, out = run(capsys, "go", "match", "Nope*")
    assert code == 0 and out.out.strip() == "no matches"


def test_an_error_from_the_editor_side_is_a_failure(fake_project, capsys):
    fake_project.bridge.respond("exec", {"result": json.dumps({"error": "no scene file Assets/X.unity"})})
    code, out = run(capsys, "go", "match", "A*", "--scene", "Assets/X.unity")
    assert code != 0
    assert "no scene file Assets/X.unity" in out.out + out.err


# ---- comp ensure ---------------------------------------------------------------------------------

def test_comp_ensure_prints_each_object_and_a_summary(fake_project, capsys):
    reply = {"type": "BoxCollider", "scene": "Assets/E.unity", "matched": 2, "added": 1, "updated": 1,
             "skipped": 0, "saved": True, "note": "", "objects": ["Wave1/Enemy_01 added", "Enemy_13 updated"]}
    fake_project.bridge.respond("exec", {"result": json.dumps(reply)})
    code, out = run(capsys, "comp", "ensure", "BoxCollider", "--match", "Enemy_*", "--scene", "Assets/E.unity",
                    "--inactive", "--set", "isTrigger=true", "--set", "size=[1,2,1]", "--save")
    assert code == 0
    assert out.out.splitlines() == ["/Wave1/Enemy_01 added", "/Enemy_13 updated",
                                    "2 matched: 1 added, 1 updated, 0 skipped; saved Assets/E.unity"]
    sent = exec_code(fake_project.bridge)
    assert 'var typeName = @"BoxCollider";' in sent and "bool save = true;" in sent


def test_comp_ensure_shows_why_the_scene_was_not_saved(fake_project, capsys):
    reply = {"type": "BoxCollider", "scene": "Assets/E.unity", "matched": 1, "added": 1, "updated": 0, "skipped": 0,
             "saved": False, "note": "left open with unsaved changes (add --save)", "objects": ["A added"]}
    fake_project.bridge.respond("exec", {"result": json.dumps(reply)})
    _, out = run(capsys, "comp", "ensure", "BoxCollider", "--match", "A")
    assert out.out.splitlines()[-1] == ("1 matched: 1 added, 0 updated, 0 skipped; not saved "
                                        "(left open with unsaved changes (add --save))")


def test_comp_ensure_needs_a_pattern(fake_project, capsys):
    code, _ = run(capsys, "comp", "ensure", "BoxCollider")
    assert code != 0
    assert fake_project.bridge.requests_of("exec") == []


def test_comp_ensure_refuses_dotted_set_names_before_calling_the_editor(fake_project, capsys):
    code, out = run(capsys, "comp", "ensure", "BoxCollider", "--match", "A", "--set", "a.b=1")
    assert code != 0
    assert "plain fields only" in out.out + out.err
    assert fake_project.bridge.requests_of("exec") == []
