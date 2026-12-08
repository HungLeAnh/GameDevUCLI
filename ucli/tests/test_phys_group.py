"""phys: the 20 physics commands are native specs on ucli's own bridge (wire type `phys.<name>`, no tool/action).

The wire key for the search method is `search_method` here (every other group sends `searchMethod`).
"""
import pytest

from ucli import registry
from ucli.groups import load_group

COMMANDS = ["get-settings", "set-settings", "get-collision-matrix", "set-collision-matrix",
            "create-physics-material", "configure-physics-material", "assign-physics-material",
            "add-joint", "configure-joint", "remove-joint", "raycast", "raycast-all", "linecast",
            "shapecast", "overlap", "apply-force", "get-rigidbody", "configure-rigidbody", "validate",
            "simulate-step"]


def phys_specs():
    load_group("phys")
    return registry.specs_of("phys")


def params_of(argv):
    load_group("phys")
    spec, rest = registry.resolve(argv)
    return spec, registry.parse_params(spec, rest)


def test_phys_has_the_twenty_commands():
    assert sorted(spec.name for spec in phys_specs()) == sorted(COMMANDS)


@pytest.mark.parametrize("spec", phys_specs(), ids=lambda spec: spec.name)
def test_a_phys_command_is_native_and_carries_no_tool_or_action(spec):
    assert spec.native and spec.tool is None and spec.action is None
    assert spec.wire_type == f"phys.{spec.name}"


def test_the_search_method_goes_out_as_search_method():
    spec, params = params_of(["phys", "get-rigidbody", "Body", "--by", "by_path"])
    assert spec.wire_type == "phys.get-rigidbody"
    assert params == {"target": "Body", "search_method": "by_path"}


def test_a_query_sends_its_key_value_pairs_and_options():
    _, params = params_of(["phys", "raycast", "--dimension", "2d", "origin=[0,1]", "direction=[0,-1]",
                           "--max-distance", "50"])
    assert params == {"dimension": "2d", "origin": [0, 1], "direction": [0, -1], "max_distance": 50.0}


def test_a_rigidbody_change_sends_its_fields_as_properties():
    _, params = params_of(["phys", "configure-rigidbody", "Body", "--set", "mass=2"])
    assert params == {"target": "Body", "properties": {"mass": 2}}


def test_a_joint_is_added_by_type_with_its_connected_body():
    _, params = params_of(["phys", "add-joint", "Body", "hinge", "--connected-body", "Other"])
    assert params == {"target": "Body", "joint_type": "hinge", "connected_body": "Other"}
