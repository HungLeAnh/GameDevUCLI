"""snap / diff: store the visible UI (`ui` text plus the `here` line) and show what changed since."""
from __future__ import annotations

import difflib

from .. import project, runner, snaps
from ..context import EXIT_FAILED, Context, Result, UcliError, usage_error
from ..here import with_here_fields
from .dsl import agent_spec, flag, pos


def run_snap(ctx: Context, params: dict) -> Result:
    name = snaps.validate_name(params.get("name") or snaps.DEFAULT_NAME)
    ui_text = current_ui_text(ctx)
    here = runner.call_agent_data(ctx, "here", with_here_fields(ctx, {}))
    snaps.save(project_hash_of(ctx), name, f"{snaps.HEADER_PREFIX}{here.get('here', '')}\n{ui_text}\n")
    return Result(True, f"saved snap '{name}' ({len(ui_text.splitlines())} lines)")


def run_diff(ctx: Context, params: dict) -> Result:
    name = snaps.validate_name(params.get("name") or snaps.DEFAULT_NAME)
    stored = snaps.load(project_hash_of(ctx), name)
    if stored is None:
        hint = "ucli snap" if name == snaps.DEFAULT_NAME else f"ucli snap {name}"
        raise UcliError(f"no snap '{name}' (run: {hint})", EXIT_FAILED)
    exact = bool(params.get("exact"))
    changes = changed_lines(snaps.normalize(stored, exact), snaps.normalize(current_ui_text(ctx), exact))
    data = {"added": [c[2:] for c in changes if c[0] == "+"], "removed": [c[2:] for c in changes if c[0] == "-"]}
    if not changes:
        return Result(True, f"no changes vs '{name}'", data)
    summary = f"diff vs '{name}': +{len(data['added'])} -{len(data['removed'])}"
    return Result(True, "\n".join([summary] + changes), data)


def changed_lines(old: list[str], new: list[str]) -> list[str]:
    """Only the `- line` / `+ line` entries of the difference, in scan order."""
    return [entry for entry in difflib.ndiff(old, new) if entry[0] in "+-"]


def current_ui_text(ctx: Context) -> str:
    return str(runner.call_agent_data(ctx, "ui", {}).get("text", ""))


def project_hash_of(ctx: Context) -> str:
    if ctx.project_root is None:
        raise usage_error("snap/diff need a Unity project (run inside one or pass --project)")
    return project.project_hash(project.data_path(ctx.project_root))


agent_spec("snap", None, run_snap, [pos("name", required=False, help="default: last")],
           help="store the current `ui` text (and the `here` line) for `diff`")
agent_spec("diff", None, run_diff,
           [pos("name", required=False, help="default: last"),
            flag("exact", help="keep #ids and coordinates in the comparison")],
           help="what changed on screen since `snap`: +/- lines only (ids and coordinates ignored)")
