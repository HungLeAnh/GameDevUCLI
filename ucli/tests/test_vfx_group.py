"""Slice 8d: the vfx group (particles, VFX Graph, lines, trails) runs on ucli's own bridge.

The request type is `vfx.<command>`; the params keep the spelling the MCP tool used (`searchMethod`, `assetName`...).
"""
import pytest

from ucli import cli, registry
from ucli.groups import load_group

EXPECTED_COMMANDS = 62

PARTICLE_COMMANDS = 18
GRAPH_COMMANDS = 23
LINE_COMMANDS = 13
TRAIL_COMMANDS = 8


def vfx_specs():
    load_group("vfx")
    return registry.specs_of("vfx")


def test_vfx_has_every_command_it_had_on_mcp():
    assert len(vfx_specs()) == EXPECTED_COMMANDS


@pytest.mark.parametrize("prefix, count", [("particle-", PARTICLE_COMMANDS), ("vfx-", GRAPH_COMMANDS),
                                           ("line-", LINE_COMMANDS), ("trail-", TRAIL_COMMANDS)])
def test_each_family_keeps_its_commands(prefix, count):
    assert len([spec for spec in vfx_specs() if spec.name.startswith(prefix)]) == count


def test_every_vfx_command_is_native_and_carries_no_tool_or_action():
    for spec in vfx_specs():
        assert spec.native, spec.name
        assert spec.tool is None and spec.action is None, spec.name
        assert spec.wire_type == f"vfx.{spec.name}"


CASES = [
    (["vfx", "particle-play", "Fx", "--by", "by_name"], "vfx.particle-play",
     {"target": "Fx", "searchMethod": "by_name"}),
    (["vfx", "particle-play", "Fx", "--with-children"], "vfx.particle-play",
     {"target": "Fx", "withChildren": True}),
    (["vfx", "particle-create", "--target", "Fx"], "vfx.particle-create", {"target": "Fx"}),
    (["vfx", "particle-set-main", "Fx", "duration=2", "looping=false"], "vfx.particle-set-main",
     {"target": "Fx", "duration": 2, "looping": False}),
    (["vfx", "particle-enable-module", "Fx", "noise", "--enabled", "true"], "vfx.particle-enable-module",
     {"target": "Fx", "module": "noise", "enabled": True}),
    (["vfx", "particle-add-burst", "Fx", "--time", "0", "--count", "10"], "vfx.particle-add-burst",
     {"target": "Fx", "time": 0.0, "count": 10}),
    (["vfx", "line-set-position", "Ln", "--index", "1", "position=[0,0,1]"], "vfx.line-set-position",
     {"target": "Ln", "index": 1, "position": [0, 0, 1]}),
    (["vfx", "line-set-material", "Ln", "--material", "Assets/M.mat"], "vfx.line-set-material",
     {"target": "Ln", "materialPath": "Assets/M.mat"}),
    (["vfx", "line-create-circle", "target=Ln", "radius=2", "segments=8"], "vfx.line-create-circle",
     {"target": "Ln", "radius": 2, "segments": 8}),
    (["vfx", "trail-set-time", "Tr", "2"], "vfx.trail-set-time", {"target": "Tr", "time": 2.0}),
    (["vfx", "trail-emit", "Tr", "position=[0,1,0]"], "vfx.trail-emit", {"target": "Tr", "position": [0, 1, 0]}),
    (["vfx", "vfx-create-asset", "Sparks", "--folder", "Assets/Fx", "--overwrite"], "vfx.vfx-create-asset",
     {"assetName": "Sparks", "folderPath": "Assets/Fx", "overwrite": True}),
    (["vfx", "vfx-assign-asset", "Fx", "Assets/Fx/Sparks.vfx"], "vfx.vfx-assign-asset",
     {"target": "Fx", "assetPath": "Assets/Fx/Sparks.vfx"}),
    (["vfx", "vfx-set-float", "Fx", "Rate", "1.5"], "vfx.vfx-set-float",
     {"target": "Fx", "parameter": "Rate", "value": 1.5}),
    (["vfx", "vfx-set-vector3", "Fx", "Dir", "value=[1,2,3]"], "vfx.vfx-set-vector3",
     {"target": "Fx", "parameter": "Dir", "value": [1, 2, 3]}),
    (["vfx", "vfx-set-texture", "Fx", "Tex", "--texture-path", "Assets/T.png"], "vfx.vfx-set-texture",
     {"target": "Fx", "parameter": "Tex", "texturePath": "Assets/T.png"}),
    (["vfx", "vfx-send-event", "Fx", "--event", "OnPlay"], "vfx.vfx-send-event",
     {"target": "Fx", "eventName": "OnPlay"}),
    (["vfx", "vfx-set-playback-speed", "Fx", "0.5"], "vfx.vfx-set-playback-speed",
     {"target": "Fx", "playRate": 0.5}),
    (["vfx", "vfx-set-seed", "Fx", "7"], "vfx.vfx-set-seed", {"target": "Fx", "seed": 7}),
]


@pytest.mark.parametrize("argv, wire_type, expected", CASES, ids=lambda value: value if isinstance(value, str) and value.startswith("vfx.") else None)
def test_a_vfx_command_sends_its_wire_type_and_param_keys(fake_project, capsys, argv, wire_type, expected):
    fake_project.bridge.respond(wire_type, None, "done")

    code = cli.main(argv)

    assert code == 0, capsys.readouterr().out
    assert fake_project.bridge.requests_of(wire_type) == [expected]
    assert capsys.readouterr().out.strip() == "done"


def test_a_vfx_graph_command_without_the_package_prints_the_bridge_error_and_exits_1(fake_project, capsys):
    fake_project.bridge.respond_failure("vfx.vfx-play", "vfx needs com.unity.visualeffectgraph")

    code = cli.main(["vfx", "vfx-play", "Fx"])

    assert code == 1
    captured = capsys.readouterr()
    assert "vfx needs com.unity.visualeffectgraph" in captured.out + captured.err
