"""gfx and prof on ucli's own bridge: every command is a native spec whose wire type is `<group>.<command>`, and the
arguments land on the param keys the C# handlers read (Bridge/Tools/Graphics, Bridge/Tools/Profiler)."""
import pytest

from ucli import registry
from ucli.groups import load_group

COMMAND_COUNTS = {"gfx": 39, "prof": 13}

MAPPING_CASES = [
    (["gfx", "volume-create", "--name", "Post", "--global", "--priority", "2"],
     "gfx.volume-create", {"name": "Post", "is_global": True, "priority": 2}),
    (["gfx", "skybox-set-fog", "--enabled", "true", "--mode", "Linear", "--start", "1", "--end", "50"],
     "gfx.skybox-set-fog", {"fog_enabled": True, "fog_mode": "Linear", "fog_start": 1.0, "fog_end": 50.0}),
    (["gfx", "bake-set-settings", "settings={\"lightmapResolution\":10}"],
     "gfx.bake-set-settings", {"settings": {"lightmapResolution": 10}}),
    (["gfx", "feature-reorder", "2,0,1"], "gfx.feature-reorder", {"order": ["2", "0", "1"]}),
    (["gfx", "skybox-set-material", "Assets/Sky.mat"], "gfx.skybox-set-material", {"material_path": "Assets/Sky.mat"}),
    (["prof", "get-counters", "Memory", "--counters", "Mesh Count,Texture Count"],
     "prof.get-counters", {"category": "Memory", "counters": ["Mesh Count", "Texture Count"]}),
    (["prof", "get-object-memory", "GoldenCube"], "prof.get-object-memory", {"object_path": "GoldenCube"}),
    (["prof", "frame-debugger-get-events", "--page-size", "3"],
     "prof.frame-debugger-get-events", {"page_size": 3}),
]


def specs(group: str) -> list[registry.Spec]:
    load_group(group)
    return registry.specs_of(group)


@pytest.mark.parametrize("group", sorted(COMMAND_COUNTS))
def test_the_group_keeps_every_command_it_had(group):
    assert len(specs(group)) == COMMAND_COUNTS[group]


@pytest.mark.parametrize("group", sorted(COMMAND_COUNTS))
def test_every_command_of_the_group_is_served_by_the_own_bridge(group):
    for spec in specs(group):
        assert spec.native and spec.tool is None and spec.action is None, spec.name
        assert spec.wire_type == f"{group}.{spec.name}"


@pytest.mark.parametrize("argv, wire_type, expected", MAPPING_CASES, ids=lambda case: str(case)[:40])
def test_arguments_map_to_the_handler_param_keys(argv, wire_type, expected):
    load_group(argv[0])
    spec, rest = registry.resolve(argv)
    assert spec.wire_type == wire_type
    assert registry.parse_params(spec, rest) == expected
