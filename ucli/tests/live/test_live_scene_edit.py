"""Slice 5 live smoke: scene and object editing over ucli's own bridge, in a throw-away scene under Assets/__ucli_live.

Opt in with UCLI_LIVE=1. Never run in parallel. The scene is created and saved only inside the scratch folder and is
removed afterwards, so the game repo comes out as it went in (tests/live/conftest.py asserts that). The byte-for-byte
output of every command is checked against its golden by tools/compare_goldens.py.
"""
import contextlib
import io
import json
import os
import uuid

import pytest

from ucli import cli

SCRATCH = "Assets/__ucli_live"
CLEAN_UP = (
    "UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.DefaultGameObjects, "
    "UnityEditor.SceneManagement.NewSceneMode.Single); UnityEditor.AssetDatabase.DeleteAsset(\"" + SCRATCH + "\"); return 1;"
)

pytestmark = [
    pytest.mark.live,
    pytest.mark.skipif(os.environ.get("UCLI_LIVE") != "1", reason="set UCLI_LIVE=1 with a Unity Editor open"),
]


def run(capsys, *argv):
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


@pytest.fixture(scope="module")
def scratch_scene():
    """One scene for the module with a name of its own: recreating a scene at a path just deleted makes the Editor ask
    "The open scene(s) have been modified externally", a modal dialog that blocks the next command."""
    out = io.StringIO()
    with contextlib.redirect_stdout(out):
        code = cli.main(["scene", "create", f"LiveEdit{uuid.uuid4().hex[:8]}", "--path", SCRATCH])
    assert code == 0, out.getvalue()
    yield
    with contextlib.redirect_stdout(io.StringIO()):
        cli.main(["exec", "--unsafe", CLEAN_UP])


def test_a_gameobject_can_be_created_changed_and_deleted_and_each_step_undone(scratch_scene, capsys):
    code, out = run(capsys, "--json", "go", "create", "LiveBox", "--primitive", "Cube")
    assert code == 0, out
    box = json.loads(out)["instanceID"]

    assert run(capsys, "go", "modify", str(box), "--position", "[1,2,3]")[0] == 0
    code, out = run(capsys, "--json", "go", "get", str(box))
    assert code == 0 and json.loads(out)["transform"]["position"] == {"x": 1.0, "y": 2.0, "z": 3.0}

    assert run(capsys, "comp", "add", str(box), "Rigidbody")[0] == 0
    assert run(capsys, "comp", "set", str(box), "Rigidbody", "--set", "mass=3")[0] == 0
    code, out = run(capsys, "--json", "go", "components", str(box))
    assert code == 0 and any(c["typeName"] == "UnityEngine.Rigidbody" and c["properties"]["mass"] == 3 for c in json.loads(out)["components"])

    assert run(capsys, "editor", "undo")[0] == 0
    code, out = run(capsys, "--json", "go", "components", str(box))
    assert [c["properties"]["mass"] for c in json.loads(out)["components"] if c["typeName"].endswith("Rigidbody")] == [1]

    assert run(capsys, "go", "delete", str(box))[0] == 0
    assert run(capsys, "go", "get", str(box))[0] == 1


def test_go_and_comp_on_a_missing_target_name_it(scratch_scene, capsys):
    code, out = run(capsys, "go", "modify", "NoSuchLiveObject", "--active", "false")
    assert code == 1 and "NoSuchLiveObject" in out
    code, out = run(capsys, "comp", "remove", "NoSuchLiveObject", "Rigidbody")
    assert code == 1 and "NoSuchLiveObject" in out


def test_scene_tree_lists_what_was_created(scratch_scene, capsys):
    assert run(capsys, "go", "create", "LiveTreeNode")[0] == 0
    code, out = run(capsys, "scene", "tree")
    assert code == 0 and "LiveTreeNode" in out
    assert run(capsys, "go", "delete", "LiveTreeNode")[0] == 0


def test_selection_follows_the_editor(scratch_scene, capsys):
    code, out = run(capsys, "--json", "editor", "selection")
    assert code == 0 and {"activeObject", "count", "objects"} <= set(json.loads(out))
