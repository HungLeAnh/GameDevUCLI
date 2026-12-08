"""Slice 6: the in-game agent from the client side — ui / click / wait-ui / here, Play-mode routing of the
reflect ops, project config, and route.resolve_route — against FakeAgent and FakeBridge."""
import json

import pytest

from tests.fakes import FakeAgent
from ucli import agent as agent_module
from ucli import cli, projconfig, route
from ucli.context import Context
from ucli.registry import Spec

EDIT_MODE_STATE = {"editor": {"play_mode": {"is_playing": False}, "active_scene": {"name": "MainMenu"}},
                   "compilation": {"is_compiling": False}}


def run(capsys, *argv):
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


@pytest.fixture
def agent(fake_project, state_home):
    with FakeAgent(state_dir=state_home, project_hash=fake_project.hash) as fake:
        yield fake


def write_config(fake_project, text):
    folder = fake_project.root / ".ucli"
    folder.mkdir(exist_ok=True)
    (folder / "config.toml").write_text(text, encoding="utf-8")


# ---- ui ------------------------------------------------------------------------------------------

def test_ui_prints_the_agent_rendered_scan_verbatim(agent, capsys):
    text = '== PopupStarPass (order 30)\n#1 [b] Btn_Claim "CLAIM" (540,1600)\n#2 [t] "Season 1"'
    agent.respond("ui", {"text": text, "count": 2})
    code, out = run(capsys, "ui")
    assert code == 0
    assert out == text + "\n"
    assert agent.requests_of("ui") == [{}]


def test_ui_sends_its_flags_to_the_agent(agent, capsys):
    agent.respond("ui", {"text": "(no visible UI)", "count": 0})
    run(capsys, "ui", "--all", "--text", "--under", "/Canvas/Shop")
    assert agent.requests_of("ui") == [{"all": True, "text": True, "under": "/Canvas/Shop"}]


def test_ui_is_capped_only_by_an_explicit_limit(agent, capsys):
    agent.respond("ui", {"text": "\n".join(f"#{i} [t] \"x\"" for i in range(1, 6)), "count": 5})
    code, out = run(capsys, "ui", "--limit", "2")
    assert out.splitlines() == ['#1 [t] "x"', '#2 [t] "x"', "… +3 more (--limit)"]


def test_ui_without_a_running_agent_exits_3(fake_project, capsys):
    code, out = run(capsys, "ui")
    assert code == 3
    assert out.startswith("error: no ucli agent")


def test_ui_with_a_stale_port_file_exits_3(fake_project, state_home, capsys):
    state_home.mkdir(parents=True, exist_ok=True)
    (state_home / f"agent-{fake_project.hash}.json").write_text(json.dumps({"port": 1, "pid": 1}), encoding="utf-8")
    code, out = run(capsys, "ui")
    assert code == 3
    assert out.startswith("error: ")


def test_a_device_target_with_no_device_connected_exits_3(fake_project, monkeypatch, capsys):
    import subprocess
    from ucli import adb
    monkeypatch.setattr(adb, "run", lambda args, serial=None, timeout=0: subprocess.CompletedProcess(
        args, 0, b"List of devices attached", b""))
    code, out = run(capsys, "-d", "ui")
    assert code == 3
    assert out.splitlines()[0].startswith("error: no device connected")


def test_agent_requests_carry_a_timeout_for_the_main_thread(agent, capsys):
    agent.respond("ui", {"text": "x"})
    run(capsys, "--timeout", "7", "ui")
    assert agent.envelopes[-1]["timeout_ms"] == 7000


# ---- click ---------------------------------------------------------------------------------------

def test_click_prints_the_here_line_the_agent_returns(agent, capsys):
    agent.respond("click", {"here": "scene=MainMenu t=12.5s fps=60 ts=1 top=PopupShop"})
    code, out = run(capsys, "click", "#12")
    assert code == 0
    assert out == "scene=MainMenu t=12.5s fps=60 ts=1 top=PopupShop\n"
    assert agent.requests_of("click") == [{"target": "#12", "settle_ms": 300}]


def test_click_sends_force_settle_and_the_project_here_fields(agent, fake_project, capsys):
    write_config(fake_project, '[here.fields]\ncoins = "S:Wallet.coins"\n')
    agent.respond("click", {"here": "scene=A"})
    run(capsys, "click", "Btn_Close", "--force", "--settle", "50")
    assert agent.requests_of("click") == [
        {"target": "Btn_Close", "force": True, "settle_ms": 50, "extra": {"coins": "S:Wallet.coins"}}]


def test_an_ambiguous_click_prints_the_candidates_and_exits_1(agent, capsys):
    candidates = [f'#{i} [b] Btn_{i} "OK" ({i},{i})' for i in range(1, 4)]
    agent.respond_failure("click", "ambiguous 'OK': 3 matches", candidates)
    code, out = run(capsys, "click", "OK")
    assert code == 1
    assert out.splitlines() == ["error: ambiguous 'OK': 3 matches"] + candidates


# ---- wait-ui -------------------------------------------------------------------------------------

def test_wait_ui_prints_the_elapsed_time_once_the_element_shows(agent, capsys):
    agent.respond("wait_ui", {"met": True, "elapsed_ms": 1234})
    code, out = run(capsys, "wait-ui", "Play", "--timeout", "5")
    assert (code, out) == (0, "found after 1.2s\n")
    assert agent.requests_of("wait_ui") == [{"target": "Play", "wait_ms": 5000}]
    assert agent.envelopes[-1]["timeout_ms"] > 5000


def test_wait_ui_gone_waits_for_the_element_to_disappear(agent, capsys):
    agent.respond("wait_ui", {"met": True, "elapsed_ms": 400})
    code, out = run(capsys, "wait-ui", "Loading", "--gone")
    assert out == "gone after 0.4s\n"
    assert agent.requests_of("wait_ui")[0]["gone"] is True


def test_wait_ui_that_runs_out_of_time_exits_4(agent, capsys):
    agent.respond("wait_ui", {"met": False, "elapsed_ms": 2000})
    code, out = run(capsys, "wait-ui", "Play", "--timeout", "2")
    assert code == 4
    assert out.startswith("error: timeout: 'Play' not visible after 2s")


# ---- here ----------------------------------------------------------------------------------------

def test_here_prints_the_agent_line_and_sends_no_extra_without_config(agent, capsys):
    agent.respond("here", {"here": "scene=MainMenu t=3s fps=60 ts=1"})
    code, out = run(capsys, "here")
    assert (code, out) == (0, "scene=MainMenu t=3s fps=60 ts=1\n")
    assert agent.requests_of("here") == [{}]


def test_here_sends_the_project_config_fields_as_extra(agent, fake_project, capsys):
    write_config(fake_project, '[here.fields]\ncoins = "S:Wallet.coins"\nlevel = "T:Game.level"\n')
    agent.respond("here", {"here": "scene=A coins=3 level=?"})
    run(capsys, "here")
    assert agent.requests_of("here") == [{"extra": {"coins": "S:Wallet.coins", "level": "T:Game.level"}}]


def test_here_falls_back_to_the_bridge_in_edit_mode(fake_project, capsys):
    fake_project.bridge.respond("status", EDIT_MODE_STATE)
    code, out = run(capsys, "here")
    assert (code, out) == (0, "edit scene=MainMenu compiling=no\n")


def test_here_says_when_the_editor_plays_without_an_agent(fake_project, capsys):
    state = json.loads(json.dumps(EDIT_MODE_STATE))
    state["editor"]["play_mode"]["is_playing"] = True
    fake_project.bridge.respond("status", state)
    code, out = run(capsys, "here")
    assert out == "play scene=MainMenu compiling=no agent=none\n"


# ---- project config ------------------------------------------------------------------------------

def test_a_missing_project_config_is_empty(tmp_path):
    assert projconfig.load(tmp_path) == projconfig.ProjectConfig({}, {})


def test_here_fields_may_also_sit_directly_under_the_here_table(fake_project):
    write_config(fake_project, '[here]\ncoins = "S:Wallet.coins"\n[aliases]\nhome = "click Btn_Home"\n')
    config = projconfig.load(fake_project.root)
    assert config == projconfig.ProjectConfig({"coins": "S:Wallet.coins"}, {"home": "click Btn_Home"})


def test_a_broken_project_config_warns_once_and_is_empty(fake_project, capsys):
    write_config(fake_project, "[here.fields\n")
    config = projconfig.load(fake_project.root)
    err = capsys.readouterr().err
    assert config == projconfig.ProjectConfig({}, {})
    assert err.startswith("warning: ") and len(err.splitlines()) == 1


# ---- route.resolve_route -------------------------------------------------------------------------

REFLECT = Spec(group="get", name=None, route="bridge")
AGENT_ONLY = Spec(group="ui", name=None, route="agent")


def ctx_for(fake_project, target="editor"):
    return Context(project_root=fake_project.root, target=target)


def test_route_device_target_goes_to_the_agent(fake_project):
    assert route.resolve_route(REFLECT, ctx_for(fake_project, "device")) == "agent"


def test_route_agent_only_spec_goes_to_the_agent(fake_project):
    assert route.resolve_route(AGENT_ONLY, ctx_for(fake_project)) == "agent"


def test_route_live_agent_goes_to_the_agent(agent, fake_project):
    assert route.resolve_route(REFLECT, ctx_for(fake_project)) == "agent"


def test_route_without_a_port_file_goes_to_the_bridge(fake_project):
    assert route.resolve_route(REFLECT, ctx_for(fake_project)) == "bridge"


def test_route_with_a_stale_port_file_goes_to_the_bridge(fake_project, state_home):
    state_home.mkdir(parents=True, exist_ok=True)
    (state_home / f"agent-{fake_project.hash}.json").write_text('{"port": 1, "pid": 1}', encoding="utf-8")
    assert route.resolve_route(REFLECT, ctx_for(fake_project)) == "bridge"


# ---- reflect ops while playing -------------------------------------------------------------------

def test_get_goes_to_the_agent_while_playing(agent, fake_project, capsys):
    agent.respond("get", {"value": "10"})
    code, out = run(capsys, "get", "S:Player.health")
    assert (code, out) == (0, "10\n")
    assert agent.requests_of("get") == [{"expr": "S:Player.health"}]
    assert fake_project.bridge.requests_of("get") == []


def test_set_dump_and_invoke_go_to_the_agent_while_playing(agent, capsys):
    agent.respond("set", {"value": "5"})
    agent.respond("dump", {"text": "Player\n  health: 5"})
    agent.respond("invoke", None)
    assert run(capsys, "set", "S:Player.health", "5")[1] == "5\n"
    assert run(capsys, "dump", "S:Player", "--depth", "1")[1] == "Player\n  health: 5\n"
    assert run(capsys, "invoke", "S:Player.Heal()")[1] == "ok\n"
    assert agent.requests_of("set") == [{"expr": "S:Player.health", "value": "5"}]
    assert agent.requests_of("dump") == [{"expr": "S:Player", "depth": 1}]


def test_find_goes_to_the_agent_with_the_default_limit(agent, capsys):
    agent.respond("find", {"total": 3, "items": ["/A (Button)"]})
    code, out = run(capsys, "find", "Button")
    assert out.splitlines() == ["/A (Button)", "… +2 more (--limit)"]
    assert agent.requests_of("find") == [{"expr": "Button", "limit": 50}]


def test_asset_expressions_stay_on_the_bridge_while_playing(agent, fake_project, capsys):
    fake_project.bridge.respond("get", {"value": "Hero (Sprite)"})
    code, out = run(capsys, "get", "A:Assets/Hero.png")
    assert out == "Hero (Sprite)\n"
    assert agent.requests_of("get") == []


def test_asset_expressions_on_a_device_are_editor_only(fake_project, capsys):
    code, out = run(capsys, "-d", "get", "A:Assets/Hero.png")
    assert code == 1
    assert "Editor only" in out


# ---- agent token ---------------------------------------------------------------------------------

def test_agent_requests_carry_the_token_from_the_port_file(agent, capsys):
    agent.respond("here", {"here": "scene=A"})
    code, _ = run(capsys, "here")
    assert code == 0
    assert agent.envelopes[-1]["token"] == agent.token


def test_a_port_file_with_a_wrong_token_is_refused_by_the_agent(agent, capsys):
    agent.respond("ui", {"text": "x"})
    agent.port_file.write_text(json.dumps({"port": agent.port, "pid": 1, "token": "0" * 32}), encoding="utf-8")
    code, out = run(capsys, "ui")
    assert code == 1
    assert out.splitlines()[0] == "error: bad or missing agent token"
    assert agent.requests_of("ui") == []


def test_a_request_over_the_agents_one_megabyte_limit_is_refused_before_sending(agent, capsys):
    agent.respond("set", {"value": "x"})
    code, out = run(capsys, "set", "S:Player.name", "x" * (1024 * 1024))
    assert code == 1
    assert "1 MB" in out.splitlines()[0]
    assert agent.envelopes == []


def test_the_agent_endpoint_reads_port_and_token(agent, fake_project):
    endpoint = agent_module.agent_endpoint(ctx_for(fake_project))
    assert (endpoint.port, endpoint.token) == (agent.port, agent.token)


@pytest.mark.parametrize("content", [
    '{"port": true, "token": "t"}',
    '{"port": 0, "token": "t"}',
    '{"port": 70000, "token": "t"}',
    '{"port": "7777", "token": "t"}',
    '[]',
    '',
])
def test_a_malformed_agent_port_file_names_no_agent_and_routes_to_the_bridge(fake_project, state_home, content):
    state_home.mkdir(parents=True, exist_ok=True)
    (state_home / f"agent-{fake_project.hash}.json").write_text(content, encoding="utf-8")
    assert agent_module.agent_endpoint(ctx_for(fake_project)) is None
    assert route.resolve_route(REFLECT, ctx_for(fake_project)) == "bridge"


def test_a_port_file_naming_an_impostor_peer_routes_to_the_bridge(fake_project, state_home):
    state_home.mkdir(parents=True, exist_ok=True)
    impostor = fake_project.bridge  # answers on its port, but greets as some other server
    (state_home / f"agent-{fake_project.hash}.json").write_text(
        json.dumps({"port": impostor.port, "pid": 1, "token": "t"}), encoding="utf-8")
    assert route.resolve_route(REFLECT, ctx_for(fake_project)) == "bridge"


def test_the_token_leads_every_agent_request_so_a_large_first_frame_passes_the_pre_token_cap(monkeypatch):
    sent = []
    client = agent_module.AgentClient(50777, 2, token="cd" * 16)
    monkeypatch.setattr(client, "_exchange_once", lambda payload, timeout=None: sent.append(payload) or
                        {"status": "success", "result": {}})
    client.request("ui", {"filter": "x" * 100_000})
    assert sent[0].startswith(b'{"token": "' + b"cd" * 16 + b'"')
