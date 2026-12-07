"""Slice 6 live smoke: assets, scripts, prefab stage, batch and raw calls over ucli's own bridge.

Opt in with UCLI_LIVE=1. Never run in parallel. Everything is made inside the scratch folder Assets/__ucli_live and removed
afterwards, so the game repo comes out as it went in (tests/live/conftest.py asserts that). The byte-for-byte output of each
command is checked against its golden by tools/compare_goldens.py; these tests check that the commands do what they say.
Scripts: `script create` / `script delete` start a compile (and a domain reload) of the whole project, so that round trip only
runs with UCLI_LIVE_SCRIPTS=1; reading, hashing and validating an existing script is always safe.
"""
import json
import os
import uuid

import pytest

from ucli import cli

SCRATCH = "Assets/__ucli_live"
CLEAN_UP = "UnityEditor.AssetDatabase.DeleteAsset(\"" + SCRATCH + "\"); return 1;"

pytestmark = [
    pytest.mark.live,
    pytest.mark.skipif(os.environ.get("UCLI_LIVE") != "1", reason="set UCLI_LIVE=1 with a Unity Editor open"),
]


def run(capsys, *argv):
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


def run_json(capsys, *argv):
    code, out = run(capsys, "--json", *argv)
    assert code == 0, out
    return json.loads(out)


@pytest.fixture(scope="module")
def folder():
    """A folder of its own per module run (a path deleted earlier in the Editor session is not reused)."""
    path = f"{SCRATCH}/Assets{uuid.uuid4().hex[:8]}"
    assert cli.main(["asset", "folder", path]) == 0
    yield path
    cli.main(["exec", "--unsafe", CLEAN_UP])


def test_an_asset_can_be_created_modified_duplicated_moved_and_deleted(folder, capsys):
    mat = f"{folder}/Live.mat"
    created = run_json(capsys, "asset", "create", mat, "Material", "--set", "color=[1,0,0,1]")
    assert created["path"] == mat and created["assetType"] == "UnityEngine.Material" and not created["isFolder"]

    assert run(capsys, "asset", "modify", mat, "--set", "color=[0,1,0,1]")[0] == 0

    copy = f"{folder}/Copies/LiveCopy.mat"
    duplicated = run_json(capsys, "asset", "duplicate", mat, copy)
    assert duplicated["path"] == copy and duplicated["guid"] != created["guid"]

    moved_to = f"{folder}/Moved.mat"
    moved = run_json(capsys, "asset", "move", copy, moved_to)
    assert moved["path"] == moved_to and moved["guid"] == duplicated["guid"]
    assert run(capsys, "asset", "info", copy)[0] == 1

    found = run_json(capsys, "asset", "search", "Live", "--path", folder)
    assert found["totalAssets"] == 1 and found["assets"][0]["path"] == mat

    assert run(capsys, "asset", "import", mat)[0] == 0
    code, out = run(capsys, "asset", "delete", moved_to)
    assert code == 0 and out.strip() == f"Asset '{moved_to}' deleted successfully."
    code, out = run(capsys, "asset", "info", moved_to)
    assert code == 1 and out.strip() == f"error: Asset not found at path: {moved_to}"


def test_a_folder_that_exists_is_answered_and_the_roots_cannot_be_deleted(folder, capsys):
    code, out = run(capsys, "asset", "folder", folder)
    assert code == 0 and "isFolder: true" in out
    code, out = run(capsys, "asset", "delete", "Assets")
    assert code == 1 and "root folder" in out


def test_a_prefab_is_made_from_a_scene_object_and_edited_through_the_stage(folder, capsys):
    scene = f"LivePrefab{uuid.uuid4().hex[:8]}"
    assert run(capsys, "scene", "create", scene, "--path", SCRATCH)[0] == 0
    try:
        assert run(capsys, "go", "create", "LivePrefabSource", "--primitive", "Sphere")[0] == 0
        path = f"{folder}/LivePrefab.prefab"
        made = run_json(capsys, "prefab", "create", "LivePrefabSource", path)
        assert made["prefabPath"] == path and made["instanceName"] == "LivePrefab" and made["wasReplaced"] is False

        info = run_json(capsys, "prefab", "info", path)
        assert info["rootObjectName"] == "LivePrefab" and info["isVariant"] is False

        assert run_json(capsys, "prefab", "stage") == {"isOpen": False}
        opened = run_json(capsys, "prefab", "open", path)
        assert opened["enteredPrefabStage"] is True and opened["rootName"] == "LivePrefab"
        stage = run_json(capsys, "prefab", "stage")
        assert stage["isOpen"] is True and stage["assetPath"] == path and stage["mode"] == "InIsolation"
        assert run_json(capsys, "prefab", "save") == {"prefabPath": path, "saved": True}
        assert run_json(capsys, "prefab", "close") == {"prefabPath": path}
        assert run_json(capsys, "prefab", "stage") == {"isOpen": False}
    finally:
        cli.main(["prefab", "close"])
        cli.main(["exec", "--unsafe", "UnityEditor.SceneManagement.EditorSceneManager.NewScene("
                  "UnityEditor.SceneManagement.NewSceneSetup.DefaultGameObjects, UnityEditor.SceneManagement.NewSceneMode.Single); return 1;"])


def test_a_batch_runs_in_one_round_trip_and_reports_each_line(folder, capsys, monkeypatch, tmp_path):
    script = tmp_path / "live.ucli"
    script.write_text(f"asset folder {folder}/B\nasset info {folder}/NoSuchThing.mat\nasset info {folder}/B\ncall scene.active\n",
                      encoding="utf-8")
    code, out = run(capsys, "batch", "-f", str(script))
    lines = out.splitlines()
    assert code == 1
    assert lines[0].startswith("[1] path: ") and "isFolder: true" in out
    assert f"[2] error: Asset not found at path: {folder}/NoSuchThing.mat" in lines
    assert any(line.startswith("[3] path: ") for line in lines) and any(line.startswith("[4] buildIndex: ") for line in lines)


def test_a_batch_with_stop_on_error_stops_at_the_first_failing_line(folder, capsys, tmp_path):
    script = tmp_path / "stop.ucli"
    script.write_text(f"asset info {folder}/NoSuchThing.mat\nasset folder {folder}/NeverMade\n", encoding="utf-8")
    code, out = run(capsys, "batch", "--stop-on-error", "-f", str(script))
    assert code == 1 and out.splitlines() == [f"[1] error: Asset not found at path: {folder}/NoSuchThing.mat"]
    assert run(capsys, "asset", "info", f"{folder}/NeverMade")[0] == 1


def test_a_batch_of_more_than_25_lines_is_split_and_all_of_it_runs(folder, capsys, tmp_path):
    script = tmp_path / "many.ucli"
    script.write_text("call scene.active\n" * 30, encoding="utf-8")
    code, out = run(capsys, "batch", "-f", str(script))
    assert code == 0 and "[30] buildIndex: " in out


def test_call_reaches_a_wire_type_by_its_name_and_the_manifest_lists_them(capsys):
    code, out = run(capsys, "--json", "call", "scene.active")
    assert code == 0 and set(json.loads(out)) >= {"name", "path", "isLoaded"}
    manifest = {entry["type"]: entry for entry in run_json(capsys, "call", "bridge.manifest")}
    assert manifest["bridge.batch"]["maxCommands"] == 25
    assert {"asset.move", "script.sha", "prefab.stage"} <= set(manifest)
    code, out = run(capsys, "call", "no.such.type")
    assert code == 1 and "unknown tool" in out


def test_a_script_is_read_hashed_and_validated(folder, capsys, tmp_path):
    """Needs a script the project already has (never a new one): the first .cs found under Assets/Scripts or Assets."""
    found = run_json(capsys, "asset", "search", "t:MonoScript", "--page-size", "1", "--path", "Assets")
    if not found["assets"]:
        pytest.skip("the project has no script")
    asset = found["assets"][0]
    name, directory = asset["name"], os.path.dirname(asset["path"])
    read = run_json(capsys, "script", "read", name, "--path", directory)
    sha = run_json(capsys, "script", "sha", name, "--path", directory)
    assert read["path"] == asset["path"] and read["uri"].endswith(asset["path"]) and sha["path"] == asset["path"]
    assert len(sha["sha256"]) == 64 and sha["lengthBytes"] > 0
    code, out = run(capsys, "script", "validate", name, "--path", directory, "--level", "basic")
    assert code == 0


@pytest.mark.skipif(os.environ.get("UCLI_LIVE_SCRIPTS") != "1", reason="creating a script recompiles the project: UCLI_LIVE_SCRIPTS=1")
def test_a_script_is_created_validated_and_deleted(folder, capsys):
    name = f"UcliLive{uuid.uuid4().hex[:8]}"
    created = run_json(capsys, "script", "create", name, "--path", folder, "--script-type", "MonoBehaviour")
    assert created["scheduledRefresh"] is False and created["uri"].endswith(f"{folder}/{name}.cs")
    assert run(capsys, "refresh", "--wait")[0] == 0
    read = run_json(capsys, "script", "read", name, "--path", folder)
    assert f"public class {name} : MonoBehaviour" in read["contents"]
    assert run(capsys, "script", "validate", name, "--path", folder)[0] == 0
    assert run_json(capsys, "script", "delete", name, "--path", folder) == {"deleted": True}
    assert run(capsys, "refresh", "--wait")[0] == 0
    assert run(capsys, "script", "read", name, "--path", folder)[0] == 1
