"""doctor: one line per environment check (`ok|warn|FAIL name: detail`). Each check is a function returning a Check;
a check that raises is reported as FAIL rather than aborting the report."""
from __future__ import annotations

from dataclasses import dataclass
from pathlib import Path

from .. import adb, agent, bridge, discovery, editors, files, project
from ..context import EXIT_FAILED, EXIT_OK, Context, Result
from .dsl import local_spec


@dataclass(frozen=True)
class Check:
    status: str  # ok | warn | FAIL
    name: str
    detail: str

    def line(self) -> str:
        return f"{self.status} {self.name}: {self.detail}"


def run_doctor(ctx: Context, params: dict) -> Result:
    checks = [*project_checks(ctx), *bridge_checks(ctx), *agent_checks(ctx), *tool_checks(ctx)]
    failed = any(check.status == "FAIL" for check in checks)
    return Result(not failed, "\n".join(check.line() for check in checks),
                  [check.__dict__ for check in checks], EXIT_FAILED if failed else EXIT_OK)


def guarded(name: str, check) -> Check:
    try:
        return check()
    except Exception as exc:  # a broken check must not hide the others
        return Check("FAIL", name, f"{type(exc).__name__}: {exc}")


def project_checks(ctx: Context) -> list[Check]:
    if ctx.project_root is None:
        return [Check("FAIL", "project", "not inside a Unity project (use --project)")]
    root = ctx.project_root
    return [Check("ok", "project", root.as_posix()),
            Check("ok", "hash", project_hash_of(root)),
            guarded("editor", lambda: editor_version_check(root))]


def project_hash_of(root: Path) -> str:
    return project.project_hash(project.data_path(root))


def editor_version_check(root: Path) -> Check:
    version = editors.project_editor_version(root)
    if version is None:
        return Check("FAIL", "editor", "ProjectSettings/ProjectVersion.txt unreadable")
    installed = version in editors.installed_editors()
    return Check("ok" if installed else "warn", "editor", f"project {version} {'installed' if installed else 'not installed'}")


def bridge_checks(ctx: Context) -> list[Check]:
    """The Editor's ucli bridge, in the order a failure would be diagnosed: switch, discovery file, Editor pid,
    status, ping, token."""
    if ctx.project_root is None:
        return []
    hash_ = project_hash_of(ctx.project_root)
    off_pid = discovery.disabled_by(hash_)
    if off_pid is not None:
        return [Check("warn", "bridge-enabled", f"off for this user (Editor pid {off_pid}); turn it on in "
                                                 "Preferences > ucli > Editor bridge")]
    dead_pid = _dead_editor_pid(hash_)
    found = discovery.read_discovery(hash_)
    if dead_pid is not None:
        return [Check("warn", "pid", f"Editor pid {dead_pid} is gone (stale discovery file removed)")]
    if found is None:
        return [Check("warn", "bridge", "no discovery file (Editor closed?)")]
    return [Check("ok", "bridge-enabled", "on"),
            Check("ok", "discovery", discovery.discovery_path(hash_).as_posix()),
            Check("ok", "pid", f"{found.pid} alive"),
            Check("ok", "status", f"port={found.port} unity={found.unity_version}"
                                  f"{' reloading' if found.reloading else ''}"),
            *answer_checks(found)]


def _dead_editor_pid(hash_: str) -> int | None:
    pid = discovery.recorded_pid(hash_)
    return pid if pid is not None and not discovery.pid_alive(pid) else None


def answer_checks(found: discovery.BridgeDiscovery) -> list[Check]:
    if found.reloading:
        return [Check("warn", "ping", "not checked while the Editor reloads"),
                Check("warn", "token", "not checked while the Editor reloads")]
    if not bridge.answers_ping(found.port):
        return [Check("warn", "ping", f"port {found.port} does not answer"),
                Check("warn", "token", "not checked (no ping)")]
    accepted = bridge.token_accepted(found.port, found.token)
    return [Check("ok", "ping", "answers"),
            Check("ok" if accepted else "FAIL", "token",
                  "accepted" if accepted else "the bridge rejected the token in the discovery file "
                                              "(stale file? restart the Editor)")]


def agent_checks(ctx: Context) -> list[Check]:
    port = agent.agent_port(ctx)
    return [Check("ok" if port else "warn", "agent", f"port={port}" if port else "no agent port file (not in Play mode)")]


def tool_checks(ctx: Context) -> list[Check]:
    return [*adb_checks(ctx), rg_check()]


def rg_check() -> Check:
    found = files.find_rg()
    if found:
        return Check("ok", "rg", found)
    return Check("warn", "rg", "not found (refs and loc use the slower Python scan)")


def adb_checks(ctx: Context) -> list[Check]:
    try:
        path = adb.find_adb(ctx.project_root)
    except Exception as exc:
        return [Check("warn", "adb", str(exc))]
    adb.use_project(ctx.project_root)
    found = guarded("devices", lambda: Check("ok", "devices", ", ".join(adb.describe(d) for d in adb.devices()) or "none"))
    return [Check("ok", "adb", path.as_posix()), found]


local_spec("doctor", None, run_doctor, help="one line per check: project, Editor, bridge (switch, discovery file, pid, ping, token), agent, adb, rg")
