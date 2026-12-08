import threading
import time

import pytest

from tests.fakes import BRIDGE_RELOADED_WHILE_RUNNING, BRIDGE_RELOADING, BRIDGE_TIMED_OUT_QUEUED, BRIDGE_TIMED_OUT_WHILE_RUNNING, BRIDGE_TOKEN_REJECTED, RESET, FakeBridge, FinalReply, tool_failure
from ucli.bridge import MAX_REQUEST_BYTES, BridgeClient, BridgeError, connect_bridge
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


def test_every_request_carries_the_discovered_token_and_the_timeout_in_ms(fake_project):
    fake_project.bridge.respond("status", {})
    connect_bridge(make_context(fake_project, timeout=2.5)).request("status", {})
    envelope, = fake_project.bridge.envelopes
    assert envelope["token"] == fake_project.bridge.token
    assert envelope["timeout_ms"] == 2500


def test_a_wrong_token_is_refused_with_the_bridge_error_and_nothing_runs(fake_project):
    fake_project.bridge.respond("status", {})
    client = BridgeClient(fake_project.bridge.port, 2, token="0" * 32)
    with pytest.raises(BridgeError) as caught:
        client.request("status", {})
    assert caught.value.kind == "tool"
    assert str(caught.value) == BRIDGE_TOKEN_REJECTED
    assert fake_project.bridge.requests == []


def test_a_request_over_the_bridge_size_cap_is_refused_before_sending(fake_project):
    client = connect_bridge(make_context(fake_project))
    with pytest.raises(BridgeError) as caught:
        client.request("exec", {"code": "x" * MAX_REQUEST_BYTES})
    assert caught.value.kind == "protocol"
    assert fake_project.bridge.connection_count == 0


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


def test_wrong_handshake_raises_protocol_error(tmp_path):
    with FakeBridge(handshake="HELLO SOMETHING ELSE") as impostor:
        client = BridgeClient(impostor.port, timeout=2)
        with pytest.raises(BridgeError) as caught:
            client.request("x", {})
    assert caught.value.kind == "protocol"


def test_connection_waits_while_the_discovery_file_says_reloading_then_succeeds(fake_project):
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
    bridge.kick_older_connections = True  # e.g. an Editor restart dropped the session's socket
    session = connect_bridge(make_context(fake_project))
    session.request("get_editor_state", {})
    assert BridgeClient(bridge.port, timeout=2).ping() is True  # another client connects: the fake kicks the session
    assert session.request("get_editor_state", {})["data"] == {"ok": True}
    assert len(bridge.requests_of("get_editor_state")) == 2


def test_two_clients_alternating_on_one_bridge_both_succeed(fake_project):
    bridge = fake_project.bridge
    bridge.respond("whoami", {"who": "me"})
    port = bridge.port
    first = BridgeClient(port, 3, bridge.token, recover=lambda: port)
    second = BridgeClient(port, 3, bridge.token, recover=lambda: port)
    try:
        for _ in range(3):
            assert first.request("whoami", {})["data"] == {"who": "me"}
            assert second.request("whoami", {})["data"] == {"who": "me"}
    finally:
        first.close()
        second.close()
    assert len(bridge.requests_of("whoami")) == 6


def test_a_server_that_is_not_a_ucli_bridge_is_not_spoken_to(fake_project):
    with FakeBridge(handshake="WELCOME SOMETHING-ELSE 1") as mcp:
        with pytest.raises(BridgeError) as caught:
            BridgeClient(mcp.port, 2, mcp.token).request("x", {})
    assert caught.value.kind == "protocol"
    assert "ucli bridge" in str(caught.value)
    assert mcp.requests == []


def test_discovery_prefers_the_explicit_port_and_keeps_the_discovered_token(fake_project, tmp_path):
    with FakeBridge() as other:
        other.token = fake_project.bridge.token
        other.respond("whoami", {"who": "other"})
        context = Context(project_root=fake_project.root, port=other.port, timeout=2)
        assert connect_bridge(context).request("whoami", {})["data"] == {"who": "other"}


def test_no_discovery_file_is_not_running_after_the_grace_period(fake_project):
    fake_project.bridge.quit()
    started = time.monotonic()
    with pytest.raises(UcliError) as caught:
        connect_bridge(make_context(fake_project, timeout=30))
    assert str(caught.value) == "Unity Editor not running for this project"
    assert caught.value.exit_code == 3
    assert time.monotonic() - started < 5


def test_a_discovery_file_appearing_within_the_grace_period_is_used(fake_project, monkeypatch):
    import ucli.bridge
    monkeypatch.setattr(ucli.bridge, "NOT_RUNNING_GRACE", 2.0)
    bridge = fake_project.bridge
    bridge.respond("status", {"ok": True})
    bridge.discovery_file.unlink()
    threading.Timer(0.2, bridge.write_discovery).start()
    assert connect_bridge(make_context(fake_project)).request("status", {})["data"] == {"ok": True}


def test_a_crashed_editors_discovery_file_is_removed_and_reported_as_not_running(fake_project):
    fake_project.bridge.crash()
    with pytest.raises(UcliError) as caught:
        connect_bridge(make_context(fake_project))
    assert str(caught.value) == "Unity Editor not running for this project"
    assert not fake_project.bridge.discovery_file.exists()


def test_a_bridge_turned_off_in_the_editor_is_reported_as_disabled(fake_project):
    fake_project.bridge.disable()
    with pytest.raises(UcliError) as caught:
        connect_bridge(make_context(fake_project))
    assert "turned off" in str(caught.value) and "Preferences" in str(caught.value)
    assert caught.value.exit_code == 3


def test_discovery_outside_a_project_says_to_use_project_flag():
    with pytest.raises(UcliError) as caught:
        connect_bridge(Context(project_root=None, timeout=1))
    assert str(caught.value) == "not inside a Unity project (use --project)"
    assert caught.value.exit_code == 3


def test_stale_discovery_file_with_a_dead_port_fails_after_the_grace_period_not_the_full_timeout(fake_project, monkeypatch):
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


def reload_then_reply(bridge, *replies):
    """A responder whose first answers are replies the bridge sends as a reload begins; later answers succeed."""
    pending = list(replies)

    def respond(params):
        if not pending:
            return {"status": "success", "result": {"success": True, "data": {"ok": True}}}
        bridge.begin_reload(drop_connections=False)
        bridge.end_reload(after=0.1)
        return FinalReply(tool_failure(pending.pop(0)))
    return respond


def test_a_request_a_reload_kept_from_running_is_sent_again_once_the_editor_is_back(fake_project):
    bridge = fake_project.bridge
    bridge.respond_with("asset.create", reload_then_reply(bridge, BRIDGE_RELOADING))
    started = time.monotonic()
    result = connect_bridge(make_context(fake_project)).request("asset.create", {})
    assert result["data"] == {"ok": True}
    assert time.monotonic() - started >= 0.08
    assert len(bridge.requests_of("asset.create")) == 2


def test_a_second_reload_before_the_request_could_run_is_reported_as_not_run_with_exit_3(fake_project):
    bridge = fake_project.bridge
    bridge.respond_with("asset.create", reload_then_reply(bridge, BRIDGE_RELOADING, BRIDGE_RELOADING))
    with pytest.raises(BridgeError) as caught:
        connect_bridge(make_context(fake_project)).request("asset.create", {})
    assert caught.value.kind == "unreachable"
    assert "nothing ran" in str(caught.value)
    assert len(bridge.requests_of("asset.create")) == 2


def test_a_request_running_when_a_reload_began_waits_for_the_editor_then_reports_may_have_run(fake_project):
    bridge = fake_project.bridge
    bridge.respond_with("asset.create", reload_then_reply(bridge, BRIDGE_RELOADED_WHILE_RUNNING))
    started = time.monotonic()
    with pytest.raises(UcliError) as caught:
        connect_bridge(make_context(fake_project)).request("asset.create", {})
    assert caught.value.exit_code == 3
    assert "it may have run" in str(caught.value)
    assert time.monotonic() - started >= 0.08
    assert len(bridge.requests_of("asset.create")) == 1


def test_after_a_may_have_run_reload_the_session_serves_the_next_request(fake_project):
    bridge = fake_project.bridge
    bridge.respond_with("status", reload_then_reply(bridge, BRIDGE_RELOADED_WHILE_RUNNING))
    client = connect_bridge(make_context(fake_project))
    with pytest.raises(UcliError):
        client.request("status", {})
    assert client.request("status", {})["data"] == {"ok": True}


def test_a_reload_that_never_came_back_fails_fast_instead_of_waiting_out_the_timeout(fake_project):
    fake_project.bridge.abandon_reload(seconds_ago=600)
    started = time.monotonic()
    with pytest.raises(UcliError) as caught:
        connect_bridge(make_context(fake_project, timeout=30)).request("status", {})
    assert time.monotonic() - started < 2
    assert caught.value.exit_code == 3
    assert "domain reload" in str(caught.value) and "com.gamedev.ucli" in str(caught.value)


def test_a_reload_younger_than_the_stale_limit_is_still_waited_for(fake_project, monkeypatch):
    import ucli.bridge
    monkeypatch.setattr(ucli.bridge, "RELOAD_STALE_AFTER", 60.0)
    bridge = fake_project.bridge
    bridge.respond("status", {"ok": True})
    bridge.abandon_reload(seconds_ago=30)
    bridge.end_reload(after=0.15)
    assert connect_bridge(make_context(fake_project)).request("status", {})["data"] == {"ok": True}


def test_the_token_leads_every_bridge_request_so_a_large_first_frame_passes_the_pre_token_cap():
    # Before the token is accepted the bridge reads only the first 64 KB of a frame and looks for the token there.
    framed = BridgeClient(6500, 2, token="ab" * 16)._framed({"type": "exec", "params": {"code": "x" * 100_000}})
    assert framed.startswith(b'{"token": "' + b"ab" * 16 + b'"')


def test_a_request_that_timed_out_while_its_handler_ran_exits_3_as_may_have_run(fake_project):
    fake_project.bridge.respond_failure("asset.create", BRIDGE_TIMED_OUT_WHILE_RUNNING)
    with pytest.raises(UcliError) as caught:
        connect_bridge(make_context(fake_project)).request("asset.create", {})
    assert caught.value.exit_code == 3
    assert "it may have run" in str(caught.value)
    assert len(fake_project.bridge.requests_of("asset.create")) == 1


def test_a_request_that_timed_out_while_still_queued_stays_a_tool_failure(fake_project):
    fake_project.bridge.respond_failure("asset.create", BRIDGE_TIMED_OUT_QUEUED)
    with pytest.raises(BridgeError) as caught:
        connect_bridge(make_context(fake_project)).request("asset.create", {})
    assert caught.value.kind == "tool"
    assert str(caught.value) == BRIDGE_TIMED_OUT_QUEUED
