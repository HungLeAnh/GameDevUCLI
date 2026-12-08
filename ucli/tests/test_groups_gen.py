"""Slice 9: every `gen` command on ucli's own bridge, against FakeBridge.

Provider listings and the status error are checked against the captured goldens (tests/live/goldens/atlantis/gen/).
Generation and Sketchfab import start a job and are followed through `gen.<family>-status`; search / preview poll
their own wire type while the read is in flight. The provider calls themselves are covered by the EditMode tests
(FalProviderTests, MeshyProviderTests, ...) against a fake transport; no test here or there reaches a provider.
"""
import json
from pathlib import Path

import pytest

from tests.fakes import success
from ucli import cli, registry
from ucli.groups import load_group

GOLDENS = Path(__file__).parent / "live" / "goldens" / "atlantis" / "gen"
FAMILIES = ("image", "audio", "model", "import")

# Command -> the param keys it sends (its handler reads exactly these).
NATIVE = {
    **{f"{family}-providers": set() for family in FAMILIES},
    **{f"{family}-status": {"job_id"} for family in FAMILIES},
    **{f"{family}-cancel": {"job_id"} for family in FAMILIES},
    "image-remove-background": {"imagePath"},
    "import-file": {"sourcePath", "name", "outputFolder", "targetSize", "animationType"},
    "image": {"prompt", "provider", "model", "mode", "imagePath", "imageUrl", "transparent", "asSprite", "width", "height",
              "name", "outputFolder"},
    "audio": {"prompt", "provider", "model", "duration", "name", "outputFolder"},
    "model": {"prompt", "provider", "model", "mode", "imagePath", "imageUrl", "format", "targetSize", "texture", "tier",
              "name", "outputFolder"},
    "import": {"uid", "targetSize", "name", "outputFolder"},
    "import-search": {"query", "categories", "downloadable", "count", "cursor"},
    "import-preview": {"uid"},
}
# MCP's MaxPollSeconds per generating command, kept as the command's default timeout.
DEFAULT_TIMEOUTS = {"image": 300, "audio": 600, "model": 300, "import": 300}


def run(capsys, *argv):
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


def golden(name: str) -> str:
    return (GOLDENS / name).read_text(encoding="utf-8")


def golden_data(name: str) -> dict:
    return json.loads(golden(f"{name}.json"))


@pytest.fixture(autouse=True)
def gen_group():
    load_group("gen")


def test_every_gen_command_is_native():
    names = {spec.name for spec in registry.specs_of("gen")}
    assert names == set(NATIVE)


@pytest.mark.parametrize("name", sorted(NATIVE))
def test_a_gen_command_is_native_with_its_own_wire_type(name):
    spec = registry.find("gen", name)
    assert spec.native
    assert spec.wire_type == f"gen.{name}"
    assert {arg.param_key for arg in spec.args} == NATIVE[name]


@pytest.mark.parametrize("name, seconds", sorted(DEFAULT_TIMEOUTS.items()))
def test_a_generating_command_waits_as_long_as_mcp_polled(name, seconds):
    assert registry.find("gen", name).default_timeout == seconds


def test_help_gen_lists_every_gen_command(capsys):
    code, out = run(capsys, "help", "gen")
    assert code == 0
    for name in NATIVE:
        assert f"gen {name}" in out


@pytest.mark.parametrize("family", FAMILIES)
def test_a_provider_listing_prints_its_golden(family, fake_project, capsys):
    name = f"{family}-providers"
    fake_project.bridge.respond(f"gen.{name}", golden_data(name), "1 provider(s).")
    code, out = run(capsys, "gen", name)
    assert (code, out) == (0, golden(f"{name}.txt"))
    assert fake_project.bridge.requests_of(f"gen.{name}") == [{}]


@pytest.mark.parametrize("family", FAMILIES)
def test_a_provider_listing_json_is_its_golden(family, fake_project, capsys):
    name = f"{family}-providers"
    fake_project.bridge.respond(f"gen.{name}", golden_data(name))
    code, out = run(capsys, "gen", name, "--json")
    assert code == 0
    assert json.loads(out) == golden_data(name)


def test_status_of_an_unknown_job_prints_the_golden_error_and_exits_1(fake_project, capsys):
    fake_project.bridge.respond_failure("gen.image-status", "No job found with ID 'ucli-golden-no-such-job'.")
    code, out = run(capsys, "gen", "image-status", "ucli-golden-no-such-job")
    assert (code, out) == (1, golden("image-status.txt"))
    assert fake_project.bridge.requests_of("gen.image-status") == [{"job_id": "ucli-golden-no-such-job"}]


def test_status_of_a_running_job_is_polled_until_it_is_done(fake_project, capsys):
    running = {"status": "success", "result": {
        "success": True, "message": "Image running (40%).",
        "data": {"job_id": "j1", "state": "running", "progress": 0.4},
        "pending": {"job_id": "j1", "poll": "gen.image-status", "interval_s": 0.01}}}
    done = success({"state": "done", "asset_path": "Assets/Generated/Images/cube.png", "asset_guid": "g", "progress": 1.0},
                   "Image generated: Assets/Generated/Images/cube.png")
    fake_project.bridge.respond_sequence("gen.image-status", [running, done])
    code, out = run(capsys, "gen", "image-status", "j1", "--json")
    assert code == 0
    assert json.loads(out)["state"] == "done"
    assert fake_project.bridge.requests_of("gen.image-status") == [{"job_id": "j1"}] * 2


def test_import_file_sends_its_keys(fake_project, capsys):
    fake_project.bridge.respond("gen.import-file", {"asset_path": "Assets/Generated/Imported/a.fbx", "asset_guid": "g"})
    code, _ = run(capsys, "gen", "import-file", "D:/models/a.fbx", "--name", "a", "--output-folder", "Assets/M",
                  "--target-size", "2", "--animation-type", "humanoid")
    assert code == 0
    assert fake_project.bridge.requests_of("gen.import-file") == [
        {"sourcePath": "D:/models/a.fbx", "name": "a", "outputFolder": "Assets/M", "targetSize": 2,
         "animationType": "humanoid"}]


def _pending(wire_type: str, job_id: str, message: str, data: dict) -> dict:
    return {"status": "success", "result": {"success": True, "message": message, "data": data,
                                            "pending": {"job_id": job_id, "poll": wire_type, "interval_s": 0.01}}}


def test_generate_starts_a_job_and_follows_it_to_the_asset(fake_project, capsys):
    started = _pending("gen.model-status", "j9", "3D generation started with 'meshy'. Poll the status action with this job_id.",
                       {"job_id": "j9", "provider": "meshy", "status": "pending"})
    fake_project.bridge.respond_sequence("gen.model", [started])
    running = _pending("gen.model-status", "j9", "3D model running (40%).", {"job_id": "j9", "state": "running", "progress": 0.4})
    done = success({"state": "done", "asset_path": "Assets/Generated/Models/crate.fbx", "asset_guid": "g", "progress": 1.0},
                   "3D model generated: Assets/Generated/Models/crate.fbx")
    fake_project.bridge.respond_sequence("gen.model-status", [running, done])
    code, out = run(capsys, "gen", "model", "wooden crate", "--provider", "meshy", "--format", "fbx", "--target-size", "2",
                    "--texture", "false", "--json")
    assert code == 0
    assert json.loads(out) == {"state": "done", "asset_path": "Assets/Generated/Models/crate.fbx", "asset_guid": "g",
                               "progress": 1.0}
    assert fake_project.bridge.requests_of("gen.model") == [
        {"prompt": "wooden crate", "provider": "meshy", "format": "fbx", "targetSize": 2, "texture": False}]
    assert fake_project.bridge.requests_of("gen.model-status") == [{"job_id": "j9"}] * 2


def test_a_failed_generation_exits_1_with_the_providers_reason(fake_project, capsys):
    started = _pending("gen.image-status", "j1", "Image generation started with 'fal'. Poll the status action with this job_id.",
                       {"job_id": "j1", "provider": "fal", "status": "pending"})
    fake_project.bridge.respond_sequence("gen.image", [started])
    fake_project.bridge.respond_failure("gen.image-status", "fal submit failed (HTTP 402): Exhausted balance "
                                                            "(the provider account is out of credits)")
    code, out = run(capsys, "gen", "image", "red cube")
    assert code == 1
    assert "out of credits" in out


def test_a_missing_key_is_reported_without_a_job(fake_project, capsys):
    message = ("gen fal needs an API key (set UCLI_FAL_API_KEY or MCPFORUNITY_FAL_API_KEY in the Unity Editor's "
               "environment, not ucli's shell, and restart the Editor; or store it in the OS credential store as "
               "MCPForUnity.AssetGen:fal)")
    fake_project.bridge.respond_failure("gen.audio", message)
    code, out = run(capsys, "gen", "audio", "explosion", "--duration", "2.5")
    assert code == 1
    assert "UCLI_FAL_API_KEY" in out
    assert fake_project.bridge.requests_of("gen.audio") == [{"prompt": "explosion", "duration": 2.5}]
    assert fake_project.bridge.requests_of("gen.audio-status") == []


def test_import_search_sends_its_keys_and_polls_while_the_read_is_in_flight(fake_project, capsys):
    waiting = _pending("gen.import-search", "q1", "Searching Sketchfab for 'chair'...", {"job_id": "q1"})
    results = success({"provider": "sketchfab", "results": {"results": [{"uid": "abc", "name": "Chair"}]}},
                      "Search results for 'chair'.")
    fake_project.bridge.respond_sequence("gen.import-search", [waiting, results])
    code, out = run(capsys, "gen", "import-search", "chair", "--categories", "furniture-home,architecture",
                    "--downloadable", "--count", "5", "--json")
    assert code == 0
    assert json.loads(out)["results"]["results"][0]["uid"] == "abc"
    first, poll = fake_project.bridge.requests_of("gen.import-search")
    assert first == {"query": "chair", "categories": ["furniture-home", "architecture"], "downloadable": True, "count": 5}
    assert poll == {"job_id": "q1"}


def test_import_sends_its_keys(fake_project, capsys):
    started = _pending("gen.import-status", "j2", "Sketchfab import started for 'abc'. Poll the status action with this job_id.",
                       {"job_id": "j2", "provider": "sketchfab", "status": "pending"})
    fake_project.bridge.respond_sequence("gen.import", [started])
    fake_project.bridge.respond("gen.import-status", {"state": "done", "asset_path": "Assets/Generated/Sketchfab/chair/scene.gltf",
                                                      "asset_guid": "g", "progress": 1.0},
                                "Import complete: Assets/Generated/Sketchfab/chair/scene.gltf")
    code, _ = run(capsys, "gen", "import", "abc", "--name", "chair", "--target-size", "3")
    assert code == 0
    assert fake_project.bridge.requests_of("gen.import") == [{"uid": "abc", "name": "chair", "targetSize": 3}]
