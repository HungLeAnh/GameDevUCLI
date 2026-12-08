"""Runner behavior shared by every group: pending (long-running) tool replies and batched calls."""
from pathlib import Path

import pytest

from tests.fakes import success
from ucli import runner
from ucli.bridge import BridgeError
from ucli.context import Context, UcliError


def pending(job_id, poll_type="build.status", interval=0.01, data=None, message="Build scheduled"):
    """The bridge's pending reply (plan decision 5): `result.pending` names the job and the wire type to poll."""
    result = {"success": True, "message": message,
              "pending": {"job_id": job_id, "poll": poll_type, "interval_s": interval}}
    if data is not None:
        result["data"] = data
    return {"status": "success", "result": result}


def make_context(fake_project, **overrides):
    return Context(project_root=fake_project.root, timeout=overrides.pop("timeout", 3.0), **overrides)


def test_pending_reply_is_followed_by_polling_its_poll_type_with_the_job_id_until_the_job_finishes(fake_project):
    bridge = fake_project.bridge
    bridge.respond_sequence("build.run", [pending("j1")])
    bridge.respond_sequence("build.status", [pending("j1"), success({"state": "succeeded"})])
    result = runner.call_tool(make_context(fake_project), "build.run", {"target": "x"})
    assert result["data"] == {"state": "succeeded"}
    assert bridge.requests_of("build.status") == [{"job_id": "j1"}] * 2
    assert "pending" not in result


def test_pending_reply_waits_its_interval_between_polls(fake_project, monkeypatch):
    slept = []
    monkeypatch.setattr(runner.time, "sleep", slept.append)
    bridge = fake_project.bridge
    bridge.respond_sequence("build.run", [pending("j1", interval=0.25)])
    bridge.respond_sequence("build.status", [success({"state": "done"})])
    runner.call_tool(make_context(fake_project), "build.run", {})
    assert slept == [0.25]


def test_pending_reply_that_never_finishes_times_out_with_exit_4_naming_the_job(fake_project):
    fake_project.bridge.respond_with("build.run", lambda params: pending("j9"))
    fake_project.bridge.respond_with("build.status", lambda params: pending("j9"))
    with pytest.raises(UcliError) as caught:
        runner.call_tool(make_context(fake_project, timeout=0.2), "build.run", {})
    assert caught.value.exit_code == 4
    assert "j9" in str(caught.value)


def test_pending_reply_without_a_job_id_is_returned_for_the_caller_to_show(fake_project):
    marker = {"status": "success", "result": {"success": True, "message": "baking", "pending": {"poll": "gfx.bake"}}}
    fake_project.bridge.respond_with("gfx.bake", lambda params: marker)
    result = runner.call_tool(make_context(fake_project), "gfx.bake", {})
    assert runner.is_pending(result)


def test_a_caller_can_take_the_pending_reply_itself_instead_of_polling(fake_project):
    fake_project.bridge.respond_sequence("test.run", [pending("j2", poll_type="test.job", data={"job_id": "j2"})])
    result = runner.call_tool(make_context(fake_project), "test.run", {}, follow=False)
    assert runner.pending_of(result) == {"job_id": "j2", "poll": "test.job", "interval_s": 0.01}
    assert fake_project.bridge.requests_of("test.job") == []


def test_the_runner_knows_no_mcp_pending_markers():
    source = Path(runner.__file__).read_text(encoding="utf-8")
    assert "_mcp_" not in source


def test_call_batch_splits_into_chunks_of_25_and_keeps_command_order(fake_project):
    bridge = fake_project.bridge
    bridge.respond_with("echo", lambda params: success({"n": params["n"]}))
    commands = [{"type": "echo", "params": {"n": n}} for n in range(30)]
    outcomes = runner.call_batch(make_context(fake_project), commands)
    assert [o["data"]["n"] for o in outcomes] == list(range(30))
    assert [len(p["commands"]) for p in bridge.requests_of("bridge.batch")] == [25, 5]


def test_call_batch_gives_none_for_a_failed_command(fake_project):
    bridge = fake_project.bridge
    bridge.respond("ok_tool", {"fine": 1})
    bridge.respond_failure("bad_tool", "nope")
    outcomes = runner.call_batch(make_context(fake_project), [{"type": "ok_tool", "params": {}},
                                                              {"type": "bad_tool", "params": {}}])
    assert outcomes[0]["data"] == {"fine": 1}
    assert outcomes[1] is None
