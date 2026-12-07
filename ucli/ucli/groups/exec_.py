"""exec: run C# in the Editor (wire type `exec`). A single expression is wrapped as `return <expr>;`."""
from __future__ import annotations

from ..execute import run_exec
from .dsl import flag, local_spec, opt, pos

local_spec("exec", None, run_exec,
           [pos("code", required=False, help="C# expression, or a method body (with `;` / `return`)"),
            opt("file", short="f", help="read the C# body from a file"),
            flag("unsafe", help="turn the bridge's blocked-pattern safety check off")],
           help="run C# in the Editor; prints only the returned value")
