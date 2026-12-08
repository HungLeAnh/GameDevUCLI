"""The wire contract: every command ucli's own bridge serves is in the committed manifest, with the param keys it sends.

tests/fixtures/bridge_manifest.json is the bridge's `bridge.manifest` reply (tools/write_manifest.py writes it from the
live bridge; a C# test keeps it equal to the tool table). Groups that still go through MCP for Unity stay on the
explicit pending-migration lists below; each slice shrinks them and Slice 10 empties them.
"""
import json
import pkgutil
from pathlib import Path

import pytest

from tests.fakes import success
from ucli import cli, registry, runner
from ucli.groups import __path__ as group_dir
from ucli.groups import console as console_group
from ucli.groups import load_group

MANIFEST = Path(__file__).parent / "fixtures" / "bridge_manifest.json"

# Whole groups whose bridge commands still use an MCP for Unity tool.
PENDING_GROUPS = {"anim", "cam", "gfx", "pb", "phys", "prof", "vfx"}
# Single specs of a group that is otherwise migrated.
PENDING_SPECS: set[tuple[str, str]] = {
    # gen: the commands that call a provider wait for the adapters (docs/plans/ucli-gen-providers.md).
    ("gen", "image"), ("gen", "audio"), ("gen", "model"),
    ("gen", "import"), ("gen", "import-search"), ("gen", "import-preview"),
}


def manifest() -> dict[str, dict]:
    return {entry["type"]: entry for entry in json.loads(MANIFEST.read_text(encoding="utf-8"))}


def all_specs() -> list[registry.Spec]:
    for module in pkgutil.iter_modules(group_dir):
        load_group(module.name)
    return [spec for group in registry.groups() for spec in registry.specs_of(group)]


def native_specs() -> list[registry.Spec]:
    return [spec for spec in all_specs() if spec.native]


# Args a handler consumes on the client and never puts on the wire under their own name.
LOCAL_ONLY_KEYS = {
    ("console", "new"): "`console --new` is popped by read_new and tails the console through a ucli-side cursor",
    ("missing", "scene"): "run_missing turns --scene / --prefabs into `scope` and `path`",
    ("missing", "prefabs"): "run_missing turns --scene / --prefabs into `scope` and `path`",
}


def sent_keys(spec: registry.Spec) -> set[str]:
    """Top-level param keys a spec sends: its args' keys (the first segment of a dotted key) and its fixed values."""
    keys = {arg.param_key.split(".")[0] for arg in spec.args if (spec.group, arg.param_key) not in LOCAL_ONLY_KEYS}
    return keys | set(spec.fixed)


def test_the_manifest_lists_every_entry_as_type_params_pending():
    for entry in manifest().values():
        assert set(entry) - {"maxCommands"} == {"type", "params", "pending"}
        assert isinstance(entry["params"], list) and isinstance(entry["pending"], bool)


def test_only_the_batch_entry_advertises_a_command_limit():
    assert [t for t, entry in manifest().items() if "maxCommands" in entry] == [runner.BATCH_WIRE_TYPE]


def test_the_batch_limit_is_the_same_on_both_sides():
    assert manifest()[runner.BATCH_WIRE_TYPE]["maxCommands"] == runner.MAX_COMMANDS_PER_BATCH
    assert manifest()[runner.BATCH_WIRE_TYPE]["params"] == ["commands", "stop_on_error"]


def test_the_manifest_is_sorted_by_type_without_duplicates():
    types = [entry["type"] for entry in json.loads(MANIFEST.read_text(encoding="utf-8"))]
    assert types == sorted(set(types))


def test_the_manifest_serves_its_own_listing():
    assert manifest()["bridge.manifest"]["params"] == []


@pytest.mark.parametrize("spec", native_specs(), ids=lambda spec: spec.wire_type)
def test_a_native_spec_is_in_the_manifest(spec):
    assert spec.wire_type in manifest(), f"`{spec.wire_type}` is not served by the bridge"


@pytest.mark.parametrize("spec", native_specs(), ids=lambda spec: spec.wire_type)
def test_a_native_spec_sends_only_keys_its_handler_reads(spec):
    entry = manifest().get(spec.wire_type)
    assert entry is not None
    unread = sent_keys(spec) - set(entry["params"])
    assert not unread, f"`{spec.wire_type}` sends {sorted(unread)} but the bridge never reads them"


def test_a_native_spec_carries_no_tool_or_action():
    for spec in native_specs():
        assert spec.tool is None and spec.action is None, spec.wire_type


def test_every_bridge_spec_is_native_or_on_the_pending_list():
    stragglers = [f"{spec.group} {spec.name or ''}".strip() for spec in all_specs()
                  if spec.tool is not None and not spec.native
                  and spec.group not in PENDING_GROUPS and (spec.group, spec.name) not in PENDING_SPECS]
    assert not stragglers, f"migrate these to the bridge or list them as pending: {stragglers}"


def test_the_pending_lists_name_only_specs_that_are_still_on_mcp():
    migrated = [spec for spec in all_specs() if spec.native or spec.tool is None]
    migrated_keys = {(spec.group, spec.name) for spec in migrated}
    assert not [pair for pair in PENDING_SPECS if pair in migrated_keys]
    for group in PENDING_GROUPS:
        specs = registry.specs_of(group)
        assert not specs or any(spec.tool is not None for spec in specs), group


def test_the_console_cursor_read_has_its_own_wire_type_in_the_manifest():
    entry = manifest()[console_group.READ_WIRE_TYPE]
    assert {"from", "types", "grep"} <= set(entry["params"])


def test_the_wire_type_of_a_spec_is_its_group_and_name():
    load_group("asset")
    assert registry.find("asset", "refs").wire_type == "asset.refs"
    load_group("missing")
    assert registry.find("missing", None).wire_type == "missing"


# ---- handlers that build their own requests (exec, refresh, test, close, dev agent-define) ----------------------

def answer_like_the_bridge(bridge) -> None:
    """Replies that let each handler run to its end; test.run / test.job answer as a finished job right away."""
    idle = {"compilation": {"is_compiling": False}, "assets": {"is_updating": False}}
    job = {"job_id": "j1", "status": "succeeded", "mode": "EditMode", "progress": {},
           "result": {"summary": {"passed": 1, "failed": 0, "skipped": 0, "durationSeconds": 0.1}, "results": []}}
    started = success({"job_id": "j1", "status": "running"})
    started["result"]["pending"] = {"job_id": "j1", "poll": "test.job", "interval_s": 0.01}
    bridge.respond("exec", {"result": "x"})
    bridge.respond("close", None)
    bridge.respond("go.find", {"objects": [], "totalCount": 0})
    bridge.respond("scene.hierarchy", {"nodes": [], "total": 0, "truncated": False})
    bridge.respond("refresh", {"resulting_state": "idle"})
    bridge.respond("status", idle)
    bridge.respond("console", [])
    bridge.respond_with("test.run", lambda params: started)
    bridge.respond("test.job", job)


HANDLER_COMMANDS = [
    ["exec", "1+1"],
    ["exec", "--unsafe", "return 1;"],
    ["refresh", "--wait", "--mode", "force", "--scope", "all", "--compile", "request"],
    ["test", "run", "--mode", "EditMode", "--group", "A", "--filter", "X.Y,Bare", "--category", "c", "--assembly", "a"],
    ["test", "job", "j1"],
    ["dev", "agent-define", "on"],
    ["go", "find", "x"],
    ["scene", "tree"],
]


@pytest.mark.parametrize("argv", HANDLER_COMMANDS, ids=lambda argv: " ".join(argv[:2]))
def test_a_handler_sends_only_wire_types_and_keys_the_bridge_serves(fake_project, capsys, argv):
    answer_like_the_bridge(fake_project.bridge)
    cli.main(argv)
    capsys.readouterr()
    served = manifest()
    assert fake_project.bridge.requests, "the handler sent nothing"
    for type_, params in fake_project.bridge.requests:
        assert type_ in served, f"`{' '.join(argv)}` sends `{type_}`, which the bridge does not serve"
        unread = set(params) - set(served[type_]["params"])
        assert not unread, f"`{' '.join(argv)}` sends {sorted(unread)} to `{type_}` but the bridge never reads them"


BATCH_SCRIPT = """asset search Hero --type Prefab --path Assets/Art --page 2 --page-size 5
asset info Assets/A.mat --preview
asset create Assets/M.mat Material --set color=[1,0,0,1]
asset modify Assets/M.mat --set color=[0,1,0,1]
asset folder Assets/New
asset import Assets/T.png
asset move Assets/M.mat Assets/N.mat
asset duplicate Assets/N.mat Assets/O.mat
asset delete Assets/O.mat
script read Foo --path Scripts
script create Foo --path Scripts --contents x --script-type MonoBehaviour --namespace G
script validate Foo --level basic
script sha Foo
script delete Foo
prefab info Assets/P.prefab
prefab create Door Assets/Door.prefab --overwrite --unlink --inactive
prefab open Assets/P.prefab
prefab save
prefab close --save
prefab stage
call scene.active
"""


def test_batch_lines_go_out_under_wire_types_and_keys_the_bridge_serves(fake_project, capsys, monkeypatch):
    import io
    monkeypatch.setattr("sys.stdin", io.StringIO(BATCH_SCRIPT))
    cli.main(["batch"])
    capsys.readouterr()
    served = manifest()
    commands = [c for envelope in fake_project.bridge.envelopes if envelope["type"] == runner.BATCH_WIRE_TYPE
                for c in envelope["params"]["commands"]]
    assert len(commands) == len(BATCH_SCRIPT.splitlines())
    for command in commands:
        assert command["type"] in served, f"batch sends `{command['type']}`, which the bridge does not serve"
        unread = set(command["params"]) - set(served[command["type"]]["params"])
        assert not unread, f"batch sends {sorted(unread)} to `{command['type']}` but the bridge never reads them"


def test_the_pending_test_wire_types_are_marked_pending_in_the_manifest():
    served = manifest()
    assert served["test.run"]["pending"] and served["test.job"]["pending"] and served["test.list"]["pending"]
    assert not served["exec"]["pending"] and not served["refresh"]["pending"]
