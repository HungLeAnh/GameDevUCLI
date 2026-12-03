"""Runner behavior shared by every group: pending (long-running) tool replies and batched calls."""
import pytest

from tests.fakes import success
from ucli import runner
from ucli.bridge import BridgeError
from ucli.context import Context, UcliError


def pending(job_id, message="Build scheduled", poll=0.01):
    return {"status": "success", "result": {"success": True, "_mcp_status": "pending", "_mcp_poll_interval": poll,
                                            "message": message, "data": {"job_id": job_id}}}


def make_context(fake_project, **overrides):
    return Context(project_root=fake_project.root, timeout=overrides.pop("timeout", 3.0), **overrides)


def test_pending_reply_is_followed_through_status_polls_until_the_job_finishes(fake_project):
    bridge = fake_project.bridge
    bridge.respond_sequence("manage_build", [pending("j1"), pending("j1"), success({"state": "succeeded"})])
    result = runner.call_tool(make_context(fake_project), "manage_build", {"action": "build"})
    assert result["data"] == {"state": "succeeded"}
    polls = bridge.requests_of("manage_build")[1:]
    assert polls == [{"action": "status", "job_id": "j1"}] * 2


def test_pending_reply_that_never_finishes_times_out_with_the_job_id(fake_project):
    fake_project.bridge.respond_with("manage_build", lambda params: pending("j9"))
    with pytest.raises(UcliError) as caught:
        runner.call_tool(make_context(fake_project, timeout=0.2), "manage_build", {})
    assert caught.value.exit_code == 4
    assert "j9" in str(caught.value)


def test_pending_reply_without_a_job_id_is_returned_for_the_caller_to_show(fake_project):
    marker = {"status": "success", "result": {"success": True, "_mcp_status": "pending", "message": "baking"}}
    fake_project.bridge.respond_with("manage_graphics", lambda params: marker)
    result = runner.call_tool(make_context(fake_project), "manage_graphics", {})
    assert runner.is_pending(result)


def test_call_batch_splits_into_chunks_of_25_and_keeps_command_order(fake_project):
    bridge = fake_project.bridge
    bridge.respond_with("echo", lambda params: success({"n": params["n"]}))
    commands = [{"tool": "echo", "params": {"n": n}} for n in range(30)]
    outcomes = runner.call_batch(make_context(fake_project), commands)
    assert [o["data"]["n"] for o in outcomes] == list(range(30))
    assert len(bridge.requests_of("batch_execute")) == 2


def test_call_batch_gives_none_for_a_failed_command(fake_project):
    bridge = fake_project.bridge
    bridge.respond("ok_tool", {"fine": 1})
    bridge.respond_failure("bad_tool", "nope")
    outcomes = runner.call_batch(make_context(fake_project), [{"tool": "ok_tool", "params": {}},
                                                              {"tool": "bad_tool", "params": {}}])
    assert outcomes[0]["data"] == {"fine": 1}
    assert outcomes[1] is None
