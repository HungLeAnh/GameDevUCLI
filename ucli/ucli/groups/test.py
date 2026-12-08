"""test: run Unity tests and follow the job (wire types test.run -> pending job, test.job, test.list)."""
from __future__ import annotations

import re
import time

from .. import formatters, runner
from ..context import EXIT_TESTS_FAILED, EXIT_TIMEOUT, Context, Result, UcliError
from ..output import format_result
from .dsl import local_spec, native_spec, opt, pos

RUN_WIRE_TYPE = "test.run"
JOB_WIRE_TYPE = "test.job"
JOB_POLL_SECONDS = 1.0
TERMINAL_STATES = ("succeeded", "failed", "cancelled")
RUN_ARG_KEYS = {"mode": "mode", "group": "groupNames", "category": "categoryNames", "assembly": "assemblyNames"}
_RESULT_DETAILS = {"includeFailedTests": True}
BARE_NAME_PATTERN = r"(^|\.){}(\.|\(|$)"  # a whole dot-separated segment of a test's full name


def run_tests(ctx: Context, params: dict) -> Result:
    request = {RUN_ARG_KEYS[name]: value for name, value in params.items() if name in RUN_ARG_KEYS}
    request.update(_filter_request(params.get("filter") or [], request.get("groupNames") or []))
    request.update(_RESULT_DETAILS)
    started = runner.call_tool(ctx, RUN_WIRE_TYPE, request, follow=False)
    job_id = (runner.pending_of(started) or {}).get("job_id") or (started.get("data") or {}).get("job_id")
    if not job_id:
        raise UcliError(f"{RUN_WIRE_TYPE} did not return a job id")
    label = ",".join(params.get("group") or []) or params.get("mode") or "EditMode"
    return follow_job(ctx, job_id, label)


def _filter_request(names: list[str], groups: list[str]) -> dict:
    """`--filter` names holding a `.` are full test names (exact, `testNames`). A bare class or method name has
    no `.`: it becomes a regex over the full names (`groupNames`, added to any --group), so it matches wherever it sits."""
    exact = [name for name in names if "." in name]
    bare = [BARE_NAME_PATTERN.format(re.escape(name)) for name in names if "." not in name]
    request = {"testNames": exact} if exact else {}
    if groups or bare:
        request["groupNames"] = [*groups, *bare]
    return request


def show_job(ctx: Context, params: dict) -> Result:
    return follow_job(ctx, params["id"], "")


def follow_job(ctx: Context, job_id: str, label: str) -> Result:
    """Poll test.job every second until the job is terminal (the job's own `pending` replies are followed here, so a
    timeout can print the job id to resume with)."""
    deadline = time.monotonic() + ctx.timeout
    while True:
        reply = runner.call_tool(ctx, JOB_WIRE_TYPE, {"job_id": job_id, **_RESULT_DETAILS}, follow=False)
        job = reply.get("data") or {}
        if job.get("status") in TERMINAL_STATES:
            return job_result(ctx, {**job, "label": label})
        if time.monotonic() >= deadline:
            return Result(False, f"timeout: job {job_id} still {job.get('status', 'running')} "
                                 f"({_progress(job)}); resume with: ucli test job {job_id}", job, EXIT_TIMEOUT)
        time.sleep(JOB_POLL_SECONDS)


def job_result(ctx: Context, job: dict) -> Result:
    text = format_result("test_summary", job, ctx)
    if formatters.is_failed_run(job):
        return Result(False, text, job, EXIT_TESTS_FAILED)
    if job.get("status") != "succeeded":
        return Result(False, text, job, 1)
    failed = (job.get("result") or {}).get("summary", {}).get("failed", 0)
    return Result(not failed, text, job, EXIT_TESTS_FAILED if failed else 0)


def _progress(job: dict) -> str:
    progress = job.get("progress") or {}
    return f"{progress.get('completed', 0)}/{progress.get('total', '?')}"


local_spec("test", "run", run_tests,
           [opt("mode", help="EditMode|PlayMode (default EditMode)"),
            opt("group", type="csv", help="regex of test full names, e.g. StarPass"),
            opt("filter", type="csv", help="test full names (with a `.`, exact) or a bare class/method name (regex on names)"),
            opt("category", type="csv"), opt("assembly", type="csv")],
           help="run tests; prints `G: P pass / F fail / S skip (t s)` + failures; exit 5 on failures. --filter: a full name (has a `.`) is exact, a bare class or method name is a regex on names")
local_spec("test", "job", show_job, [pos("id", help="job id from a timed-out `test run`")],
           help="resume following a test job")
native_spec("test", "list", args=[opt("mode", help="EditMode|PlayMode"), opt("filter"),
                                  opt("page-size", "page_size", type="int"), opt("cursor", type="int")],
            help="available tests")
native_spec("test", "clear", args=[],
            help="end a test job that can no longer finish (its run was killed) so `test run` works again")
