import time

import pytest

from tests.fakes import RESET, FakeBridge
from ucli.bridge import BridgeClient, BridgeError, connect_bridge
from ucli.context import Context, UcliError


def make_context(fake_project, **overrides) -> Context:
    return Context(project_root=fake_project.root, timeout=overrides.pop("timeout", 3.0), **overrides)


def test_request_returns_the_result_object_of_a_successful_tool(fake_project):
    fake_project.bridge.respond("get_editor_state", {"unity": {"unity_version": "2022.3.62f3"}}, "Retrieved.")
    result = connect_bridge(make_context(fake_project)).request("get_editor_state", {})
    assert result["success"] is True
    assert result["data"]["unity"]["unity_version"] == "2022.3.62f3"
    assert result["message"] == "Retrieved."


def test_request_sends_type_and_params_in_the_bridge_envelope(fake_project):
    fake_project.bridge.respond("manage_scene", {})
    connect_bridge(make_context(fake_project)).request("manage_scene", {"action": "get_active"})
    assert fake_project.bridge.requests == [("manage_scene", {"action": "get_active"})]


def test_tool_level_failure_raises_tool_error_with_message_and_data(fake_project):
    fake_project.bridge.respond_failure("manage_scene", "Scene not found", {"hint": "check path"})
    with pytest.raises(BridgeError) as caught:
        connect_bridge(make_context(fake_project)).request("manage_scene", {})
    assert caught.value.kind == "tool"
    assert str(caught.value) == "Scene not found"
    assert caught.value.data == {"hint": "check path"}


def test_status_error_response_raises_tool_error(fake_project):
    fake_project.bridge.respond_error("nope", "Unknown command")
    with pytest.raises(BridgeError) as caught:
        connect_bridge(make_context(fake_project)).request("nope", {})
    assert caught.value.kind == "tool"
    assert "Unknown command" in str(caught.value)


def test_ping_answers_true_for_a_live_bridge(fake_project):
    assert BridgeClient(fake_project.bridge.port, timeout=2).ping() is True


def test_ping_answers_false_when_nothing_listens(fake_project):
    port = fake_project.bridge.port
    fake_project.bridge.begin_reload()
    assert BridgeClient(port, timeout=1).ping() is False


def test_reply_slower_than_timeout_raises_timeout_without_retry(fake_project):
    fake_project.bridge.respond_with("slow", lambda params: time.sleep(0.6) or {"status": "success", "result": {"success": True}})
    with pytest.raises(BridgeError) as caught:
        connect_bridge(make_context(fake_project, timeout=0.2)).request("slow", {})
    assert caught.value.kind == "timeout"
    assert len(fake_project.bridge.requests_of("slow")) == 1


def test_wrong_handshake_raises_protocol_error(tmp_path, status_dir):
    with FakeBridge(handshake="HELLO SOMETHING ELSE") as impostor:
        client = BridgeClient(impostor.port, timeout=2)
        with pytest.raises(BridgeError) as caught:
            client.request("x", {})
    assert caught.value.kind == "protocol"


def test_connection_waits_while_status_file_says_reloading_then_succeeds(fake_project):
    bridge = fake_project.bridge
    bridge.respond("get_editor_state", {"ok": True})
    bridge.begin_reload()
    bridge.end_reload(after=0.15)
    result = connect_bridge(make_context(fake_project)).request("get_editor_state", {})
    assert result["data"] == {"ok": True}


def test_reload_that_never_finishes_raises_timeout(fake_project):
    fake_project.bridge.begin_reload()
    with pytest.raises(BridgeError) as caught:
        connect_bridge(make_context(fake_project, timeout=0.3)).request("get_editor_state", {})
    assert caught.value.kind == "timeout"


def test_reload_starting_mid_session_is_waited_out_and_the_request_retried_once(fake_project):
    bridge = fake_project.bridge
    bridge.respond("manage_scene", {"done": 1})
    client = connect_bridge(make_context(fake_project))
    assert client.request("manage_scene", {})["data"] == {"done": 1}
    bridge.begin_reload()
    bridge.end_reload(after=0.15)
    assert client.request("manage_scene", {})["data"] == {"done": 1}


def test_reset_on_a_reused_socket_is_retried_once_and_hidden_from_the_caller(fake_project):
    bridge = fake_project.bridge
    bridge.respond("get_editor_state", {"ok": True})
    client = connect_bridge(make_context(fake_project))
    client.request("get_editor_state", {})
    bridge.reset_next_requests(1)
    assert client.request("get_editor_state", {})["data"] == {"ok": True}
    assert len(bridge.requests_of("get_editor_state")) == 3


def test_reset_after_the_request_was_delivered_on_a_fresh_socket_is_never_resent(fake_project):
    bridge = fake_project.bridge
    bridge.respond("manage_asset", {"created": True})
    bridge.reset_next_requests(1)
    with pytest.raises(UcliError) as caught:
        connect_bridge(make_context(fake_project)).request("manage_asset", {"action": "create"})
    assert caught.value.exit_code == 3
    assert "it may have run" in str(caught.value)
    assert len(bridge.requests_of("manage_asset")) == 1


def test_no_resend_case_still_waits_for_the_editor_to_come_back_before_failing(fake_project):
    bridge = fake_project.bridge
    bridge.respond_with("manage_asset", lambda params: (bridge.begin_reload(), bridge.end_reload(after=0.15),
                                                        RESET)[2])
    started = time.monotonic()
    with pytest.raises(UcliError) as caught:
        connect_bridge(make_context(fake_project)).request("manage_asset", {})
    assert caught.value.exit_code == 3
    assert time.monotonic() - started >= 0.1
    assert len(bridge.requests_of("manage_asset")) == 1


def test_second_consecutive_reset_is_surfaced_because_retry_happens_only_once(fake_project):
    bridge = fake_project.bridge
    bridge.respond("get_editor_state", {"ok": True})
    client = connect_bridge(make_context(fake_project))
    client.request("get_editor_state", {})
    bridge.reset_next_requests(2)
    with pytest.raises(BridgeError) as caught:
        client.request("get_editor_state", {})
    assert caught.value.kind == "unreachable"
    assert len(bridge.requests_of("get_editor_state")) == 3


def test_idle_session_kicked_by_another_client_succeeds_through_the_one_retry(fake_project):
    bridge = fake_project.bridge
    bridge.respond("get_editor_state", {"ok": True})
    session = connect_bridge(make_context(fake_project))
    session.request("get_editor_state", {})
    assert BridgeClient(bridge.port, timeout=2).ping() is True  # another client connects: the bridge kicks the session
    assert session.request("get_editor_state", {})["data"] == {"ok": True}
    assert len(bridge.requests_of("get_editor_state")) == 2


def test_two_clients_alternating_on_one_bridge_both_succeed(fake_project):
    bridge = fake_project.bridge
    bridge.respond("whoami", {"who": "me"})
    port = bridge.port
    first = BridgeClient(port, 3, recover=lambda: port)
    second = BridgeClient(port, 3, recover=lambda: port)
    try:
        for _ in range(3):
            assert first.request("whoami", {})["data"] == {"who": "me"}
            assert second.request("whoami", {})["data"] == {"who": "me"}
    finally:
        first.close()
        second.close()
    assert len(bridge.requests_of("whoami")) == 6


def test_legacy_line_protocol_greeting_is_a_protocol_error(status_dir):
    with FakeBridge(handshake="WELCOME UNITY-MCP 1") as legacy:
        with pytest.raises(BridgeError) as caught:
            BridgeClient(legacy.port, timeout=2).request("x", {})
    assert caught.value.kind == "protocol"
    assert "FRAMING=1" in str(caught.value)


def test_discovery_prefers_the_explicit_port_over_the_status_file(fake_project, tmp_path):
    with FakeBridge() as other:
        other.respond("whoami", {"who": "other"})
        context = Context(project_root=fake_project.root, port=other.port, timeout=2)
        assert connect_bridge(context).request("whoami", {})["data"] == {"who": "other"}


def test_discovery_falls_back_to_port_file_when_status_file_is_invalid(fake_project, status_dir):
    fake_project.bridge.respond("whoami", {"who": "fallback"})
    (status_dir / f"unity-mcp-status-{fake_project.hash}.json").write_bytes(b"\x00" * 32)
    (status_dir / f"unity-mcp-port-{fake_project.hash}.json").write_text(
        f'{{"unity_port": {fake_project.bridge.port}}}', encoding="utf-8")
    assert connect_bridge(make_context(fake_project)).request("whoami", {})["data"] == {"who": "fallback"}


def test_discovery_without_any_port_source_is_a_no_editor_error(fake_project, status_dir):
    (status_dir / f"unity-mcp-status-{fake_project.hash}.json").unlink()
    with pytest.raises(UcliError) as caught:
        connect_bridge(make_context(fake_project))
    assert caught.value.exit_code == 3


def test_discovery_outside_a_project_says_to_use_project_flag(status_dir):
    with pytest.raises(UcliError) as caught:
        connect_bridge(Context(project_root=None, timeout=1))
    assert str(caught.value) == "not inside a Unity project (use --project)"
    assert caught.value.exit_code == 3


def test_stale_status_file_with_a_dead_port_fails_after_the_grace_period_not_the_full_timeout(fake_project, monkeypatch):
    import ucli.bridge
    monkeypatch.setattr(ucli.bridge, "NOT_RUNNING_GRACE", 0.2)
    fake_project.bridge.close_editor()
    started = time.monotonic()
    with pytest.raises(UcliError) as caught:
        connect_bridge(make_context(fake_project, timeout=30)).request("get_editor_state", {})
    assert time.monotonic() - started < 5
    assert str(caught.value) == "Unity Editor not running for this project"
    assert caught.value.exit_code == 3


def test_editor_closing_mid_session_with_no_reload_marker_is_reported_as_not_running(fake_project, monkeypatch):
    import ucli.bridge
    monkeypatch.setattr(ucli.bridge, "NOT_RUNNING_GRACE", 0.2)
    fake_project.bridge.respond("get_editor_state", {"ok": True})
    client = connect_bridge(make_context(fake_project, timeout=30))
    client.request("get_editor_state", {})
    fake_project.bridge.close_editor()
    with pytest.raises(UcliError) as caught:
        client.request("get_editor_state", {})
    assert caught.value.exit_code == 3


def test_a_real_reload_is_waited_out_even_past_the_grace_period(fake_project, monkeypatch):
    import ucli.bridge
    monkeypatch.setattr(ucli.bridge, "NOT_RUNNING_GRACE", 0.1)
    bridge = fake_project.bridge
    bridge.respond("get_editor_state", {"ok": True})
    bridge.begin_reload()
    bridge.end_reload(after=0.4)
    assert connect_bridge(make_context(fake_project)).request("get_editor_state", {})["data"] == {"ok": True}
