"""Commands that need no Editor, or that start one: refs, loc, elog, editors, open, close, run, btest, bbuild.
(`doctor` lives in doctor.py.) Route `local`; `close` talks to the bridge once."""
from __future__ import annotations

import re
import time
from pathlib import Path

from .. import bridge, editorlog, editors, files, i2, nunit
from ..bridge import BridgeClient, BridgeError
from ..context import (EXIT_COMPILE_ERRORS, EXIT_FAILED, EXIT_OK, EXIT_TESTS_FAILED, EXIT_TIMEOUT, EXIT_UNREACHABLE,
                       Context, Result, UcliError, usage_error)
from ..execute import EXEC_WIRE_TYPE
from ..output import format_result, limit_lines
from .dsl import flag, local_spec, opt, pos

ELOG_CURSOR = "elog_cursor"
DEFAULT_ELOG_LINES = 50
ERROR_SCAN_LINES = 20000  # how far back `elog --errors` looks for errors
FOLLOW_POLL_SECONDS = 0.5
CLOSE_POLL_SECONDS = 0.5
I2_HEAD_BYTES = 16384  # `mTerms:` sits in the first lines of a language source; the fallback scan reads no more
SEARCH_ROOTS = ("Assets", "Packages")
EXIT_EDITOR_CODE = "EditorApplication.Exit(0); return null;"
_GUID = re.compile(r"^[0-9a-f]{32}$")
_COMPILE_ERROR = re.compile(r"error CS\d+")
_BUILD_SUMMARY = re.compile(r"Build completed with a result of|Build Finished|Total build time|Total size|"
                            r"Total errors|Total warnings")


def require_root(ctx: Context) -> Path:
    if ctx.project_root is None:
        raise UcliError("not inside a Unity project (use --project)", EXIT_UNREACHABLE)
    return ctx.project_root


def search_roots(root: Path) -> list[Path]:
    return [root / name for name in SEARCH_ROOTS]


# ---- refs ----------------------------------------------------------------------------------------

def run_refs(ctx: Context, params: dict) -> Result:
    root = require_root(ctx)
    guid = guid_of(root, params["target"])
    found = files.files_containing(f"guid: {guid}", params.get("in") or files.REFERENCE_GLOBS, search_roots(root))
    paths = [relative_to(root, path) for path in found]
    return Result(True, "\n".join(limit_lines(paths, ctx.limit)) or "no references", paths)


def guid_of(root: Path, target: str) -> str:
    """The GUID itself, or the one in the `.meta` of an asset path (relative to the project root or the cwd)."""
    if _GUID.match(target):
        return target
    meta_name = target if target.endswith(".meta") else target + ".meta"
    for candidate in (root / meta_name, Path(meta_name)):
        if candidate.is_file():
            return files.find_guid(candidate)
    raise UcliError(f"no .meta file for '{target}' (give an asset path or a 32-digit guid)", EXIT_FAILED)


def relative_to(root: Path, path: str) -> str:
    prefix = root.resolve().as_posix().rstrip("/") + "/"
    return path[len(prefix):] if path.startswith(prefix) else path


# ---- loc -----------------------------------------------------------------------------------------

def run_loc(ctx: Context, params: dict) -> Result:
    query, needle = params.get("query"), params.get("search")
    if not query and not needle:
        raise usage_error("give a term key, a /regex/ over keys, or --search TEXT")
    key_matches = key_matcher(query)
    terms = [term for source in i2_sources(require_root(ctx)) for term in i2.iter_terms(Path(source))]
    languages = params.get("lang") or default_languages(terms)
    lines = [f"{term.key} | {code}: {text}" for term in terms if key_matches(term.key)
             for code, text in translations(term, languages, needle)]
    if not lines:
        return Result(False, "no matching terms", [], EXIT_FAILED)
    return Result(True, "\n".join(limit_lines(lines, ctx.limit)), lines)


def i2_sources(root: Path) -> list[str]:
    sources = files.files_containing(i2.TERMS_MARKER, ["*.asset"], search_roots(root), head_bytes=I2_HEAD_BYTES)
    if not sources:
        raise UcliError("no I2 localization source found", EXIT_FAILED)
    return sources


def key_matcher(query: str | None):
    """No query: every key. `/regex/`: a regex search over keys. Anything else: the exact key."""
    if not query:
        return lambda key: True
    if len(query) > 2 and query.startswith("/") and query.endswith("/"):
        try:
            pattern = re.compile(query[1:-1])
        except re.error as exc:
            raise usage_error(f"invalid regex {query}: {exc}") from None
        return lambda key: pattern.search(key) is not None
    return lambda key: key == query


def default_languages(terms: list[i2.Term]) -> list[str]:
    """The first language of the source (the first code of its first translated term), unless --lang says otherwise."""
    first = next((term for term in terms if term.langs), None)
    return [next(iter(first.langs))] if first else []


def translations(term: i2.Term, languages: list[str], needle: str | None):
    wanted = list(term.langs) if languages == ["all"] else languages
    for code in wanted:
        text = term.langs.get(code)
        if text is not None and (not needle or needle.lower() in text.lower()):
            yield code, text.replace("\n", "\\n")


# ---- elog ----------------------------------------------------------------------------------------

def run_elog(ctx: Context, params: dict) -> Result:
    path = editorlog.default_log_path()
    if not path.is_file():
        raise UcliError(f"no Editor log at {path}", EXIT_FAILED)
    count = params.get("lines") or DEFAULT_ELOG_LINES
    errors_only = bool(params.get("errors"))
    if params.get("follow"):
        return follow_log(path, errors_only, count, ctx.timeout)
    lines = select_lines(path, bool(params.get("new")), errors_only, count)
    return Result(True, "\n".join(lines) or "no matching lines", lines)


def select_lines(path: Path, only_new: bool, errors_only: bool, count: int) -> list[str]:
    scan = ERROR_SCAN_LINES if errors_only else count
    lines = editorlog.read_new(path, ELOG_CURSOR, scan) if only_new else editorlog.read_tail(path, scan)
    return (editorlog.filter_errors(lines) if errors_only else lines)[-count:]


def follow_log(path: Path, errors_only: bool, count: int, timeout: float) -> Result:
    """Prints the last `count` lines, then new ones as they arrive, until `timeout` (or Ctrl-C). Streams to stdout."""
    for line in select_lines(path, False, errors_only, count):
        print(line, flush=True)
    offset = editorlog.file_size(path)
    deadline = time.monotonic() + timeout
    try:
        while time.monotonic() < deadline:
            time.sleep(FOLLOW_POLL_SECONDS)
            lines, offset = editorlog.read_from(path, offset)
            for line in editorlog.filter_errors(lines) if errors_only else lines:
                print(line, flush=True)
    except KeyboardInterrupt:
        pass
    return Result(True, "")


# ---- editors / open / close ----------------------------------------------------------------------

def run_editors(ctx: Context, params: dict) -> Result:
    installed = editors.installed_editors()
    wanted = editors.project_editor_version(ctx.project_root) if ctx.project_root else None
    lines = [f"{'*' if version == wanted else ' '} {version} {folder.as_posix()}"
             for version, folder in sorted(installed.items())]
    if wanted and wanted not in installed:
        lines.append(f"project needs {wanted} (not installed)")
    return Result(True, "\n".join(lines) or "no editors found",
                  {"installed": {v: p.as_posix() for v, p in installed.items()}, "project": wanted})


def run_open(ctx: Context, params: dict) -> Result:
    root = require_root(ctx)
    exe = editors.open_project(root)
    return Result(True, f"started {exe.parent.parent.name} for {root.name}")


def run_close(ctx: Context, params: dict) -> Result:
    """Asks the Editor to exit through the bridge (unsaved changes are lost), then waits for the port to go quiet."""
    session = bridge.connect_bridge(ctx)
    port = session.port
    send_exit(port, session.token, ctx.timeout)
    if not wait_until_port_closes(port, ctx.timeout):
        raise UcliError(f"the Editor is still answering on port {port} after {ctx.timeout:g}s", EXIT_TIMEOUT)
    return Result(True, "editor closed")


def send_exit(port: int, token: str | None, timeout: float) -> None:
    """The request may never be answered (the Editor dies first): a lost connection is the expected outcome."""
    client = BridgeClient(port, timeout, token)
    try:
        client.request(EXEC_WIRE_TYPE, {"code": EXIT_EDITOR_CODE, "safety_checks": False})
    except BridgeError as exc:
        if exc.kind == "tool":
            raise UcliError(f"the Editor refused to exit: {exc}", EXIT_FAILED) from exc
    finally:
        client.close()


def wait_until_port_closes(port: int, timeout: float) -> bool:
    deadline = time.monotonic() + timeout
    while bridge.answers_ping(port):
        if time.monotonic() >= deadline:
            return False
        time.sleep(CLOSE_POLL_SECONDS)
    return True


# ---- batch mode: run / btest / bbuild ------------------------------------------------------------

def run_batch_command(ctx: Context, params: dict) -> Result:
    args = params.get("passthrough") or []
    if not args:
        raise usage_error("nothing to run: ucli run -- <unity arguments>")
    return batch_report(editors.run_batch(require_root(ctx), args, ctx.timeout), "unity", ctx)


def run_batch_tests(ctx: Context, params: dict) -> Result:
    root, mode = require_root(ctx), params.get("mode") or "EditMode"
    with editors.temporary_results_file() as xml_path:
        args = ["-runTests", "-testPlatform", mode, "-testResults", str(xml_path)]
        if params.get("filter"):
            args += ["-testFilter", ";".join(params["filter"])]
        outcome = editors.run_batch(root, args, ctx.timeout, quit_when_done=False)
        if not xml_path.is_file() or xml_path.stat().st_size == 0:
            raise no_results_error(outcome)
        data = nunit.summarize(xml_path, label=mode)
    failed = data["result"]["summary"]["failed"]
    return Result(not failed, format_result("test_summary", data, ctx), data, EXIT_TESTS_FAILED if failed else EXIT_OK)


def run_batch_build(ctx: Context, params: dict) -> Result:
    method = params["method"]
    if "." not in method:
        raise usage_error("--method needs Class.Method (a static method, namespace included)")
    args = ["-executeMethod", method, *(params.get("passthrough") or [])]
    outcome = editors.run_batch(require_root(ctx), args, ctx.timeout)
    return batch_report(outcome, f"build {method}", ctx, [line for line in outcome.log if _BUILD_SUMMARY.search(line)])


def batch_report(outcome: editors.BatchResult, label: str, ctx: Context, summary: list[str] | None = None) -> Result:
    lines = [f"{label}: exit {outcome.exit_code}", *(summary or []), *editorlog.filter_errors(outcome.log)]
    return Result(outcome.exit_code == 0, "\n".join(limit_lines(lines, ctx.limit)), lines, batch_exit_code(outcome))


def batch_exit_code(outcome: editors.BatchResult) -> int:
    if outcome.exit_code == 0:
        return EXIT_OK
    return EXIT_COMPILE_ERRORS if any(_COMPILE_ERROR.search(line) for line in outcome.log) else EXIT_FAILED


def no_results_error(outcome: editors.BatchResult) -> UcliError:
    message = f"unity exit {outcome.exit_code} and no test results were written"
    return UcliError(message, batch_exit_code(outcome) or EXIT_FAILED, editorlog.filter_errors(outcome.log)[:5])


# ---- registration --------------------------------------------------------------------------------

local_spec("refs", None, run_refs,
           [pos("target", help="asset path (e.g. Assets/Foo.prefab) or 32-digit guid"),
            opt("in", type="csv", help="only files matching these globs (default: scenes, prefabs, assets, ...)")],
           help="files that reference an asset's guid; no Editor needed (rg when installed)")
local_spec("loc", None, run_loc,
        [pos("query", required=False, help="exact term key, or /regex/ over keys"),
         opt("lang", type="csv", help="language codes, or `all` (default: the source's first language)"),
         opt("search", help="match translations (case-insensitive) instead of keys")],
        help="I2 localization terms, no Editor needed: `key | lang: text` lines")
local_spec("elog", None, run_elog,
           [flag("errors", help="only error CSxxxx / Exception / Error / Failed lines, plus the line after each"),
            flag("new", help="only lines added since the previous --new call (first call: the last --lines)"),
            opt("lines", type="int", help=f"how many lines to show (default {DEFAULT_ELOG_LINES})"),
            flag("follow", help="keep printing new lines until --timeout seconds pass")],
           help="Unity Editor.log: tail, --errors, --new, --follow")
local_spec("editors", None, run_editors, help="installed Unity Editors; * marks the project's version")
local_spec("open", None, run_open, help="start the project's Editor detached")
local_spec("close", None, run_close, help="exit the Editor via the bridge (unsaved changes are lost); waits for it to go")
local_spec("run", None, run_batch_command, passthrough=True,
           help="batch-mode Unity: run -- <unity args>; refuses while the Editor holds the project")
local_spec("btest", None, run_batch_tests,
           [opt("mode", help="EditMode|PlayMode (default EditMode)"),
            opt("filter", type="csv", help="Unity -testFilter names")],
           help="run tests in batch mode (Editor closed); same summary as `test run`, exit 5 on failures")
local_spec("bbuild", None, run_batch_build,
           [opt("method", required=True, help="Namespace.Class.Method of a static build method")],
           passthrough=True, help="batch-mode -executeMethod with the build summary; extra Unity args after --")
