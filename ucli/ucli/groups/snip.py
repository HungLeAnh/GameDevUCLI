"""snip: saved C# snippets for `exec`. `snip run` substitutes {{name}} placeholders, then runs through exec."""
from __future__ import annotations

from pathlib import Path

from .. import snippets
from ..context import Context, Result, usage_error
from ..execute import run_exec
from .dsl import flag, local_spec, opt, pos

_PARAMS_RESERVED = {"name"}


def run_save(ctx: Context, params: dict) -> Result:
    body = _body_to_save(params.get("code"), params.get("file"))
    scope = "user" if params.get("user") or ctx.project_root is None else "project"
    snippets.save(params["name"], body, scope, ctx.project_root)
    return Result(True, f"saved {params['name']} ({scope})")


def run_ls(ctx: Context, params: dict) -> Result:
    found = snippets.list_snippets(ctx.project_root)
    text = "\n".join(f"{s.name} [{s.scope}]" for s in found) or "no snippets"
    return Result(True, text, [{"name": s.name, "scope": s.scope, "path": str(s.path)} for s in found])


def run_snippet(ctx: Context, params: dict) -> Result:
    variables = {key: value for key, value in params.items() if key not in _PARAMS_RESERVED}
    body = snippets.render(snippets.load(params["name"], ctx.project_root), variables)
    return run_exec(ctx, {"code": body})


def run_rm(ctx: Context, params: dict) -> Result:
    snippets.remove(params["name"], ctx.project_root)
    return Result(True, f"removed {params['name']}")


def _body_to_save(code: str | None, file: str | None) -> str:
    if bool(code) == bool(file):
        raise usage_error("give the snippet body with exactly one of --code CODE or -f FILE")
    if code:
        return code
    try:
        return Path(file).read_text(encoding="utf-8-sig")
    except OSError as exc:
        raise usage_error(f"cannot read {file}: {exc.strerror or exc}") from exc


local_spec("snip", "save", run_save,
           [pos("name"), opt("code", help="the C# body"), opt("file", short="f", help="read the body from a file"),
            flag("user", help="save to ~/.ucli/snippets instead of the project")],
           help="save a snippet; project snippets shadow user ones")
local_spec("snip", "ls", run_ls, help="list snippets with their scope")
local_spec("snip", "run", run_snippet, [pos("name")],
           help="run a snippet through exec: snip run NAME k=v ... fills {{k}}")
local_spec("snip", "rm", run_rm, [pos("name")], help="delete a snippet (the project copy first)")
