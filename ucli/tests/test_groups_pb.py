"""pb (ProBuilder) on ucli's own bridge: 35 native commands, the wire types and keys they send, and how their replies
render (tests/live/goldens/dailycooking/pb/)."""
import json
from pathlib import Path

import pytest

from ucli import cli, registry
from ucli.groups import load_group

GOLDENS = Path(__file__).parent / "live" / "goldens" / "dailycooking" / "pb"

PB_COMMANDS = {
    "create-shape", "create-poly-shape", "create-polygon", "convert-to-probuilder", "combine-meshes", "merge-objects",
    "duplicate-and-flip", "extrude-faces", "extrude-edges", "bevel-edges", "bridge-edges", "connect-elements",
    "delete-faces", "detach-faces", "flip-normals", "merge-faces", "subdivide", "select-faces", "merge-vertices",
    "weld-vertices", "split-vertices", "move-vertices", "insert-vertex", "append-vertices-to-edge",
    "set-face-material", "set-face-color", "set-face-uvs", "set-pivot", "center-pivot", "freeze-transform",
    "set-smoothing", "auto-smooth", "get-mesh-info", "validate-mesh", "repair-mesh",
}


def pb_specs() -> list[registry.Spec]:
    load_group("pb")
    return registry.specs_of("pb")


def params_of(*argv: str) -> dict:
    load_group("pb")
    spec, rest = registry.resolve(list(argv))
    return registry.parse_params(spec, rest)


def run(capsys, *argv):
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


def test_pb_has_its_35_commands():
    assert {spec.name for spec in pb_specs()} == PB_COMMANDS


@pytest.mark.parametrize("spec", pb_specs(), ids=lambda spec: spec.name)
def test_every_pb_command_is_native_with_its_own_wire_type(spec):
    assert spec.native
    assert spec.tool is None and spec.action is None
    assert spec.wire_type == f"pb.{spec.name}"


def test_create_shape_sends_the_shape_under_properties_and_no_action():
    assert params_of("pb", "create-shape", "Cube", "properties.name=Box") == {
        "properties": {"shapeType": "Cube", "name": "Box"}}


def test_a_mesh_command_sends_target_search_method_and_its_properties():
    assert params_of("pb", "extrude-faces", "--target", "Box", "--by", "by_path",
                     'properties={"faceIndices":[0],"distance":0.5}') == {
        "target": "Box", "searchMethod": "by_path", "properties": {"faceIndices": [0], "distance": 0.5}}


def test_set_face_material_sends_the_material_path():
    assert params_of("pb", "set-face-material", "--target", "Box", "--material", "Assets/M.mat") == {
        "target": "Box", "materialPath": "Assets/M.mat"}


def test_combine_meshes_sends_its_targets_as_a_list():
    assert params_of("pb", "combine-meshes", "--targets", "A,B") == {"targets": ["A", "B"]}


@pytest.mark.parametrize("name", ["create-shape", "create-poly-shape"])
def test_a_creation_reply_renders_like_its_golden(fake_project, capsys, name):
    data = json.loads((GOLDENS / f"{name}.json").read_text(encoding="utf-8"))
    golden = (GOLDENS / f"{name}.txt").read_text(encoding="utf-8").splitlines()
    data["instanceId"] = int(golden[1].split(": ")[1])
    fake_project.bridge.respond(f"pb.{name}", data)
    argv = {"create-shape": ["Cylinder", "properties.name=GoldenPbCylinder"],
            "create-poly-shape": ['properties={"points":[[0,0,0],[1,0,0],[1,0,1],[0,0,1]],"extrudeHeight":1,'
                                  '"name":"GoldenPbPoly"}']}[name]
    code, out = run(capsys, "pb", name, *argv)
    assert code == 0
    assert out.splitlines() == golden
    assert fake_project.bridge.requests_of(f"pb.{name}")


def test_a_missing_probuilder_package_is_a_tool_error(fake_project, capsys):
    fake_project.bridge.respond_failure("pb.get-mesh-info", "pb needs com.unity.probuilder")
    code, out = run(capsys, "pb", "get-mesh-info", "--target", "Box")
    assert code == 1
    assert out.splitlines() == ["error: pb needs com.unity.probuilder"]
