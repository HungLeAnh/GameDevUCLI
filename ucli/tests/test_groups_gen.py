"""Slice 9: the `gen` commands that need no provider call, on ucli's own bridge, against FakeBridge.

Provider listings, job status and cancel, remove-background and import-file are native specs; their replies are
checked against the captured goldens (tests/live/goldens/atlantis/gen/). Generation, Sketchfab search / preview /
import wait for the provider adapters (the developer reviews docs/plans/ucli-gen-providers.md first).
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
}
# Commands that call a provider: still on MCP for Unity's tool until the adapters are written.
WAITING_FOR_ADAPTERS = {"image", "audio", "model", "import", "import-search", "import-preview"}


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


def test_every_gen_command_is_either_native_or_waiting_for_its_provider_adapter():
    names = {spec.name for spec in registry.specs_of("gen")}
    assert names == set(NATIVE) | WAITING_FOR_ADAPTERS


@pytest.mark.parametrize("name", sorted(NATIVE))
def test_a_provider_free_command_is_native_with_its_own_wire_type(name):
    spec = registry.find("gen", name)
    assert spec.native and spec.tool is None and spec.action is None
    assert spec.wire_type == f"gen.{name}"
    assert {arg.param_key for arg in spec.args} == NATIVE[name]


@pytest.mark.parametrize("name", sorted(WAITING_FOR_ADAPTERS))
def test_a_provider_command_is_not_native_yet(name):
    assert not registry.find("gen", name).native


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
