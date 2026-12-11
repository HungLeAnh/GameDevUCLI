//! runner.execute for every ported spec, and the handlers of slices 3 and 4: batch / replay / x (ucli scripts),
//! config init, install-skill, the reflect ops, the agent commands (ui, click, wait-ui, here, shot, rec), snap /
//! diff and snip. Each handler follows its Python function step for step.

use crate::agent::{call_agent, call_agent_data, runs_on_agent};
use crate::context::{
    crash, usage_error, CmdResult, Context, ErrKind, UcliError, EXIT_FAILED, EXIT_TIMEOUT, EXIT_UNREACHABLE,
};
use crate::json::{self, py_isspace, py_splitlines, py_str, Map, Value};
use crate::output::{fmt_number, int_of, limit_lines, py_get};
use crate::paths::py_path;
use crate::registry::{self, Spec};
use crate::runner::{self, Session};
use crate::util::{self, ReadError};
use std::path::{Path, PathBuf};

type Handled = Result<CmdResult, UcliError>;

const SLICE_HANDLERS: [&str; 22] = [
    "ucli.groups.core.run_status",
    "ucli.groups.core.run_help",
    "ucli.groups.core.run_batch",
    "ucli.groups.meta.run_x",
    "ucli.groups.meta.run_config_init",
    "ucli.groups.meta.run_install_skill",
    "ucli.groups.replay.run_replay",
    "ucli.groups.snip.run_save",
    "ucli.groups.snip.run_ls",
    "ucli.groups.snip.run_snippet",
    "ucli.groups.snip.run_rm",
    "ucli.groups.reflect_ops.run_reflect",
    "ucli.groups.play.run_ui",
    "ucli.groups.play.run_click",
    "ucli.groups.play.run_wait_ui",
    "ucli.groups.play.run_here",
    "ucli.groups.play.run_shot",
    "ucli.groups.play.run_rec_start",
    "ucli.groups.play.run_rec_stop",
    "ucli.groups.snap.run_snap",
    "ucli.groups.snap.run_diff",
    "",
];

/// Whether the Rust build runs this spec.
pub fn is_ported(spec: &Spec) -> bool {
    if spec.route == "bridge" && !spec.has_handler {
        return true;
    }
    let handler = spec.handler.as_deref().unwrap_or("");
    SLICE_HANDLERS.contains(&handler) && !handler.is_empty()
        || crate::handlers::handles(handler)
        || ["ucli.groups.offline.", "ucli.groups.doctor.", "ucli.groups.dev."].iter().any(|m| handler.starts_with(m))
}

fn not_ported(spec: &Spec) -> UcliError {
    usage_error(format!("{} is not ported to the Rust build yet", spec.words()))
}

/// runner.execute. `plain` = run a dual spec as its plain bridge wire type (batch.settle_dual_routes).
pub fn execute(session: &mut Session, ctx: &Context, spec: &Spec, params: &Map, plain: bool) -> Handled {
    if plain || (spec.route == "bridge" && !spec.has_handler) {
        return runner::run_bridge_spec(session, ctx, spec, params);
    }
    if let Some(handled) = crate::handlers::run(session, ctx, spec, params) {
        return handled;
    }
    let handler = spec.handler.as_deref().unwrap_or("");
    let short = handler.rsplit('.').next().unwrap_or("");
    if handler.starts_with("ucli.groups.offline.") || handler.starts_with("ucli.groups.doctor.") {
        if let Some(handled) = crate::offline::run(session, ctx, short, params) {
            return handled;
        }
    }
    if handler.starts_with("ucli.groups.dev.") {
        let short = if short == "run_shot" { "run_dev_shot" } else { short };
        let mut adb = std::mem::replace(&mut session.adb, crate::adb::Adb { hint: None });
        let handled = crate::adb::run(&mut adb, session, ctx, short, params);
        session.adb = adb;
        if let Some(handled) = handled {
            return handled;
        }
    }
    match spec.handler.as_deref().unwrap_or("").rsplit('.').next().unwrap_or("") {
        "run_status" => crate::run_status(session, ctx),
        "run_help" => crate::run_help(params),
        "run_batch" => run_batch(session, ctx, params),
        "run_x" => run_x(session, ctx, params),
        "run_config_init" => run_config_init(ctx),
        "run_install_skill" => run_install_skill(ctx, params),
        "run_replay" => run_replay(session, ctx, params),
        "run_save" => run_snip_save(ctx, params),
        "run_ls" => run_snip_ls(ctx),
        "run_snippet" => run_snippet(session, ctx, params),
        "run_rm" => run_snip_rm(ctx, params),
        "run_reflect" => run_reflect(session, ctx, spec, params),
        "run_ui" => run_ui(session, ctx, params),
        "run_click" => run_click(session, ctx, params),
        "run_wait_ui" => run_wait_ui(session, ctx, params),
        "run_here" => run_here(session, ctx, spec, params),
        "run_shot" => run_shot(session, ctx, params),
        "run_rec_start" => run_rec_start(session, ctx),
        "run_rec_stop" => run_rec_stop(session, ctx, params),
        "run_snap" => run_snap(session, ctx, params),
        "run_diff" => run_diff(session, ctx, params),
        _ => Err(not_ported(spec)),
    }
}

// ---- scripts (script.py, lines.py) ----------------------------------------------------------------------

pub struct BatchLine {
    pub ordinal: usize,
    pub spec: &'static Spec,
    pub params: Map,
    /// The dual spec runs as its plain bridge wire type (no handler).
    pub plain: bool,
}

impl BatchLine {
    fn is_plain_bridge(&self) -> bool {
        self.plain || (self.spec.route == "bridge" && !self.spec.has_handler)
    }
}

fn is_blank_or_comment(line: &str) -> bool {
    let stripped = json::py_strip(line);
    stripped.is_empty() || stripped.starts_with('#')
}

/// Whitespace-separated tokens with '...' and "..." quoting; inside double quotes only \" is an escape.
pub fn split_line(line: &str) -> Result<Vec<String>, UcliError> {
    let chars: Vec<char> = line.chars().collect();
    let mut tokens = Vec::new();
    let mut current = String::new();
    let mut in_token = false;
    let mut quote: Option<char> = None;
    let mut i = 0;
    while i < chars.len() {
        let c = chars[i];
        if let Some(q) = quote {
            if c == q {
                quote = None;
            } else if q == '"' && c == '\\' && chars.get(i + 1) == Some(&'"') {
                current.push('"');
                i += 1;
            } else {
                current.push(c);
            }
        } else if c == '"' || c == '\'' {
            quote = Some(c);
            in_token = true;
        } else if py_isspace(c) {
            if in_token {
                tokens.push(std::mem::take(&mut current));
                in_token = false;
            }
        } else {
            current.push(c);
            in_token = true;
        }
        i += 1;
    }
    if let Some(q) = quote {
        return Err(usage_error(format!("unterminated {q} quote")));
    }
    if in_token {
        tokens.push(current);
    }
    Ok(tokens)
}

/// Parse every line first so one usage error aborts before anything is sent.
pub fn parse_batch_lines(script: &str) -> Result<Vec<BatchLine>, UcliError> {
    let mut parsed = Vec::new();
    for (index, text) in py_splitlines(script).iter().enumerate() {
        if is_blank_or_comment(text) {
            continue;
        }
        let line_error = |e: UcliError| UcliError { message: format!("line {}: {}", index + 1, e.message), ..e };
        let tokens = split_line(text).map_err(line_error)?;
        let (spec, rest) = registry::resolve(&tokens).map_err(line_error)?;
        let params = crate::args::parse_params(spec, &rest).map_err(line_error)?;
        if !is_ported(spec) {
            return Err(line_error(not_ported(spec)));
        }
        parsed.push(BatchLine { ordinal: parsed.len() + 1, spec, params, plain: false });
    }
    Ok(parsed)
}

pub fn read_script(path: Option<&Value>) -> Result<String, UcliError> {
    let Some(path) = path.filter(|p| !p.is_null()) else {
        let mut bytes = Vec::new();
        let _ = std::io::Read::read_to_end(&mut std::io::stdin(), &mut bytes);
        let text = String::from_utf8_lossy(&bytes).into_owned();
        return Ok(text.replace("\r\n", "\n").replace('\r', "\n"));
    };
    let path = py_str(path);
    match util::read_text(Path::new(&path), true) {
        Ok(text) => Ok(text),
        Err(ReadError::Io(e)) => Err(usage_error(format!("cannot read {path}: {}", util::strerror(&e)))),
        Err(ReadError::Decode(m)) => Err(crash("UnicodeDecodeError", m)),
    }
}

/// script.run_line: a UcliError or PeerError becomes a failed result; anything else propagates.
pub fn run_line(session: &mut Session, ctx: &Context, line: &BatchLine) -> Handled {
    match execute(session, ctx, line.spec, &line.params, line.plain) {
        Ok(result) => Ok(result),
        Err(e) if e.kind == ErrKind::Crash => Err(e),
        Err(e) => {
            let code = if e.kind == ErrKind::Peer { EXIT_FAILED } else { e.exit_code };
            Ok(CmdResult::new(false, format!("error: {}", e.message), Value::Null, code))
        }
    }
}

/// script.run_lines: run each run, render every outcome, stop after a failing run when `stop_on_error`.
fn run_lines(
    session: &mut Session,
    ctx: &Context,
    runs: Vec<Vec<BatchLine>>,
    stop_on_error: bool,
    render: fn(&BatchLine, &CmdResult) -> String,
    execute_run: &mut dyn FnMut(&mut Session, &Context, &[BatchLine]) -> Result<Vec<CmdResult>, UcliError>,
) -> Handled {
    let mut blocks = Vec::new();
    let mut data = Vec::new();
    let mut any_failed = false;
    for run in runs {
        let outcomes = execute_run(session, ctx, &run)?;
        for (line, outcome) in run.iter().zip(outcomes.iter()) {
            blocks.push(render(line, outcome));
            data.push(outcome.data.clone());
            any_failed = any_failed || !outcome.ok;
        }
        if any_failed && stop_on_error {
            break;
        }
    }
    Ok(CmdResult::new(!any_failed, blocks.join("\n"), Value::List(data), if any_failed { EXIT_FAILED } else { 0 }))
}

// ---- batch ----------------------------------------------------------------------------------------------

const MAX_COMMANDS_PER_BATCH: usize = 25;

fn is_dual_bridge_tool(spec: &Spec) -> bool {
    spec.route == "bridge" && spec.has_handler && spec.native
}

fn run_batch(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let mut lines = parse_batch_lines(&read_script(params.get("file"))?)?;
    // a dual spec is a plain bridge call when the game is not running (one route probe per script)
    if let Some(first) = lines.iter().find(|l| is_dual_bridge_tool(l.spec)) {
        let spec = first.spec;
        if !runs_on_agent(session, ctx, spec)? {
            for line in lines.iter_mut().filter(|l| is_dual_bridge_tool(l.spec)) {
                line.plain = true;
            }
        }
    }
    let stop_on_error = params.get("stop_on_error").map(Value::truthy).unwrap_or(false);
    let mut runs: Vec<Vec<BatchLine>> = Vec::new();
    for line in lines {
        let extends = match runs.last() {
            Some(previous) => {
                previous[0].is_plain_bridge() && line.is_plain_bridge() && previous.len() < MAX_COMMANDS_PER_BATCH
            }
            None => false,
        };
        if extends {
            runs.last_mut().unwrap().push(line);
        } else {
            runs.push(vec![line]);
        }
    }
    let mut execute_run = |session: &mut Session, ctx: &Context, run: &[BatchLine]| -> Result<Vec<CmdResult>, UcliError> {
        if run[0].is_plain_bridge() {
            bridge_batch(session, ctx, run, stop_on_error)
        } else {
            Ok(vec![run_line(session, ctx, &run[0])?])
        }
    };
    run_lines(session, ctx, runs, stop_on_error, render_block, &mut execute_run)
}

fn bridge_batch(session: &mut Session, ctx: &Context, run: &[BatchLine], stop_on_error: bool) -> Result<Vec<CmdResult>, UcliError> {
    let mut commands = Vec::new();
    for line in run {
        let (type_, params) = runner::bridge_command(line.spec, &line.params)?;
        let mut command = Map::new();
        command.insert("type".into(), type_);
        command.insert("params".into(), Value::Dict(params));
        commands.push(Value::Dict(command));
    }
    let mut request = Map::new();
    request.insert("commands".into(), Value::List(commands));
    request.insert("stop_on_error".into(), Value::Bool(stop_on_error));
    let report = runner::request(session, ctx, "bridge.batch", &request)?;
    let report = report.get("data").filter(|d| d.truthy()).cloned().unwrap_or_else(|| Value::Dict(Map::new()));
    let results = match py_get(&report, "results")? {
        Some(v) => crate::output::py_iter(v)?,
        None => Vec::new(),
    };
    let mut outcomes = Vec::new();
    for (line, entry) in run.iter().zip(results.iter()) {
        if py_get(entry, "ok")?.map(Value::truthy).unwrap_or(false) {
            let result = match py_get(entry, "result")?.filter(|r| r.truthy()) {
                None => Map::new(),
                Some(Value::Dict(map)) => map.clone(),
                Some(other) => return Err(crate::output::no_attribute(other, "get")),
            };
            outcomes.push(runner::result_from_bridge(ctx, line.spec, &result)?);
        } else {
            let error = py_get(entry, "error")?.filter(|e| e.truthy()).map(py_str).unwrap_or_else(|| "failed".into());
            let data = py_get(entry, "data")?.cloned().unwrap_or(Value::Null);
            outcomes.push(CmdResult::new(false, format!("error: {error}"), data, EXIT_FAILED));
        }
    }
    Ok(outcomes)
}

fn render_block(line: &BatchLine, outcome: &CmdResult) -> String {
    let text = if outcome.text.is_empty() { "ok".to_string() } else { outcome.text.clone() };
    let mut lines = py_splitlines(&text);
    if lines.is_empty() {
        lines.push("ok".into());
    }
    let mut out = vec![format!("[{}] {}", line.ordinal, lines[0])];
    out.extend(lines[1..].iter().map(|l| format!("    {l}")));
    out.join("\n")
}

// ---- replay ---------------------------------------------------------------------------------------------

fn run_replay(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let file = params.get("file").cloned().unwrap_or(Value::Null);
    let lines = parse_batch_lines(&read_script(Some(&file))?)?;
    if lines.iter().any(|l| l.spec.group == "replay") {
        return Err(usage_error("replay: a script cannot call replay"));
    }
    let stop_on_error = params.get("stop_on_error").map(Value::truthy).unwrap_or(false);
    let runs: Vec<Vec<BatchLine>> = lines.into_iter().map(|l| vec![l]).collect();
    let mut each = |session: &mut Session, ctx: &Context, run: &[BatchLine]| -> Result<Vec<CmdResult>, UcliError> {
        run.iter().map(|line| run_line(session, ctx, line)).collect()
    };
    let result = run_lines(session, ctx, runs, stop_on_error, render_report, &mut each)?;
    Ok(CmdResult { data: Value::Null, ..result })
}

fn render_report(line: &BatchLine, outcome: &CmdResult) -> String {
    let first = if outcome.text.is_empty() {
        String::new()
    } else {
        py_splitlines(&outcome.text).into_iter().next().unwrap_or_default()
    };
    let text = format!("[{}] {} {first}", line.ordinal, if outcome.ok { "ok" } else { "fail" });
    text.trim_end().to_string()
}

// ---- x: project aliases ---------------------------------------------------------------------------------

fn run_x(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let aliases = crate::projconfig::load(ctx.project_root.as_deref()).aliases;
    let argv: Vec<String> = match params.get("argv") {
        Some(Value::List(items)) => items.iter().map(py_str).collect(),
        _ => Vec::new(),
    };
    if argv.is_empty() {
        return Ok(CmdResult::ok(alias_listing(&aliases), Value::Dict(aliases)));
    }
    let name = &argv[0];
    let Some(line) = aliases.get(name) else {
        return Err(usage_error(format!("unknown alias '{name}' (see: ucli x)")));
    };
    let mut tokens = split_line(&py_str(line))?;
    if tokens.is_empty() {
        return Err(usage_error(format!("alias '{name}' is empty")));
    }
    if tokens[0] == "x" {
        return Err(usage_error(format!("alias '{name}' cannot run x (aliases do not nest)")));
    }
    tokens.extend(argv[1..].iter().cloned());
    let (spec, rest) = registry::resolve(&tokens)
        .map_err(|e| UcliError { message: format!("alias '{name}': {}", e.message), ..e })?;
    let params = crate::args::parse_params(spec, &rest)?;
    if !is_ported(spec) {
        return Err(not_ported(spec));
    }
    run_line(session, ctx, &BatchLine { ordinal: 1, spec, params, plain: false })
}

fn alias_listing(aliases: &Map) -> String {
    if aliases.is_empty() {
        return "no aliases (add an [aliases] table to <root>/.ucli/config.toml; see: ucli config init)".into();
    }
    let width = aliases.keys().map(|k| k.chars().count()).max().unwrap_or(0);
    aliases
        .iter()
        .map(|(name, line)| format!("{name}{}  {}", " ".repeat(width - name.chars().count()), py_str(line)))
        .collect::<Vec<_>>()
        .join("\n")
}

// ---- config init / install-skill ------------------------------------------------------------------------

fn require_project(ctx: &Context) -> Result<PathBuf, UcliError> {
    ctx.project_root
        .clone()
        .ok_or_else(|| UcliError::new("not inside a Unity project (use --project)", EXIT_UNREACHABLE))
}

fn os_crash(e: &std::io::Error) -> UcliError {
    crash("OSError", crate::bridge::os_error_text(e))
}

fn run_config_init(ctx: &Context) -> Handled {
    let root = require_project(ctx)?;
    let path = root.join(".ucli").join("config.toml");
    std::fs::create_dir_all(path.parent().unwrap()).map_err(|e| os_crash(&e))?;
    let file = std::fs::OpenOptions::new().write(true).create_new(true).open(&path);
    match file {
        Ok(mut handle) => {
            let text = util::text_mode(registry::template("config_example"));
            std::io::Write::write_all(&mut handle, text.as_bytes()).map_err(|e| os_crash(&e))?;
        }
        Err(e) if e.kind() == std::io::ErrorKind::AlreadyExists => {
            return Err(UcliError::new(format!("{} already exists; not overwritten", py_path(&path)), EXIT_FAILED));
        }
        Err(e) => return Err(os_crash(&e)),
    }
    Ok(CmdResult::ok(format!("wrote {}", py_path(&path)), Value::Null))
}

/// The SKILL.md of the source checkout this binary was built from (`<checkout>/skill/SKILL.md`).
fn skill_source() -> PathBuf {
    crate::project::resolve(&Path::new(env!("CARGO_MANIFEST_DIR")).join("..").join("skill").join("SKILL.md"))
}

fn run_install_skill(ctx: &Context, params: &Map) -> Handled {
    let source = skill_source();
    if !source.is_file() {
        return Err(UcliError::new(
            format!("skill file not found: {} (ucli must run from its source checkout)", py_path(&source)),
            EXIT_FAILED,
        ));
    }
    let base = if params.get("to_project").map(Value::truthy).unwrap_or(false) {
        require_project(ctx)?
    } else {
        crate::discovery::home_dir()
    };
    let target = base.join(".claude").join("skills").join("ucli").join("SKILL.md");
    std::fs::create_dir_all(target.parent().unwrap()).map_err(|e| os_crash(&e))?;
    std::fs::copy(&source, &target).map_err(|e| os_crash(&e))?;
    Ok(CmdResult::ok(format!("installed {}", py_path(&target)), Value::Null))
}

// ---- reflect ops -----------------------------------------------------------------------------------------

fn run_reflect(session: &mut Session, ctx: &Context, spec: &Spec, params: &Map) -> Handled {
    let mut params = params.clone();
    if spec.group == "find" {
        params.insert("limit".into(), Value::Int(ctx.limit.unwrap_or(50)));
    }
    let expr = match params.get("expr") {
        Some(Value::Str(s)) => s.clone(),
        Some(other) => return Err(crate::output::no_attribute(other, "lstrip")),
        None => return Err(crash("KeyError", "'expr'")),
    };
    let on_agent = if expr.trim_start_matches(py_isspace).starts_with("A:") {
        if ctx.device {
            return Err(UcliError::new("A: is Editor only (assets cannot be loaded by path on a device)", EXIT_FAILED));
        }
        false
    } else {
        runs_on_agent(session, ctx, spec)?
    };
    let reply = if on_agent {
        call_agent(session, ctx, &spec.group, &params, None)?
    } else {
        runner::call_tool(session, ctx, &Value::Str(spec.wire_type.clone()), &params, true)?
    };
    runner::result_from_bridge(ctx, spec, &reply)
}

// ---- play: ui / click / wait-ui / here / shot / rec -----------------------------------------------------

fn get_str(data: &Value, key: &str) -> Result<String, UcliError> {
    Ok(py_get(data, key)?.map(py_str).unwrap_or_default())
}

/// here.with_here_fields: the project's here-fields ride along as `extra`.
fn with_here_fields(ctx: &Context, params: &Map) -> Map {
    let fields = crate::projconfig::load(ctx.project_root.as_deref()).here_fields;
    let mut out = params.clone();
    if !fields.is_empty() {
        out.insert("extra".into(), Value::Dict(fields));
    }
    out
}

fn run_ui(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let data = call_agent_data(session, ctx, "ui", params, None)?;
    let mut lines = py_splitlines(&get_str(&data, "text")?);
    if ctx.limit.is_some() {
        lines = limit_lines(lines, ctx.limit);
    }
    Ok(CmdResult::ok(lines.join("\n"), data))
}

fn run_click(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let request = with_here_fields(ctx, params);
    let data = match call_agent_data(session, ctx, "click", &request, None) {
        Ok(data) => data,
        Err(e) => {
            if let Value::List(items) = &e.data {
                let details = items.iter().map(py_str).collect();
                return Err(UcliError { details, ..e });
            }
            return Err(e);
        }
    };
    Ok(CmdResult::ok(get_str(&data, "here")?, data))
}

fn run_wait_ui(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let wait_seconds = ctx.timeout;
    let mut request = params.clone();
    request.insert("wait_ms".into(), Value::Int((wait_seconds * 1000.0).trunc() as i64));
    let data = call_agent_data(session, ctx, "wait_ui", &request, Some(wait_seconds + 5.0))?;
    let gone = params.get("gone").map(Value::truthy).unwrap_or(false);
    if !py_get(&data, "met")?.map(Value::truthy).unwrap_or(false) {
        let state = if gone { "still visible" } else { "not visible" };
        let target = params.get("target").map(py_str).unwrap_or_default();
        return Err(UcliError::new(
            format!("timeout: '{target}' {state} after {}s", fmt_number(&Value::Float(wait_seconds))),
            EXIT_TIMEOUT,
        ));
    }
    let elapsed_ms = match py_get(&data, "elapsed_ms")? {
        Some(v) => int_of(v)?,
        None => Value::Int(0),
    };
    let seconds = elapsed_ms.as_f64().unwrap_or(0.0) / 1000.0;
    Ok(CmdResult::ok(format!("{} after {:.1}s", if gone { "gone" } else { "found" }, seconds), data))
}

fn run_here(session: &mut Session, ctx: &Context, spec: &Spec, params: &Map) -> Handled {
    if runs_on_agent(session, ctx, spec)? {
        let request = with_here_fields(ctx, params);
        let data = call_agent_data(session, ctx, "here", &request, None)?;
        return Ok(CmdResult::ok(get_str(&data, "here")?, data));
    }
    let reply = runner::call_tool(session, ctx, &Value::Str("status".into()), &Map::new(), true)?;
    let state = reply.get("data").filter(|d| d.truthy()).cloned().unwrap_or_else(|| Value::Dict(Map::new()));
    Ok(CmdResult::ok(edit_here_line(&state), state))
}

/// `edit scene=X compiling=no` (or `play … agent=none`): the bridge's view when no agent answers.
fn edit_here_line(state: &Value) -> String {
    let dig = |path: &[&str]| crate::output::dig(state, path).map(Value::truthy).unwrap_or(false);
    let playing = dig(&["editor", "play_mode", "is_playing"]);
    let compiling = dig(&["compilation", "is_compiling"]) || dig(&["compilation", "is_domain_reload_pending"]);
    let scene = crate::output::dig(state, &["editor", "active_scene", "name"])
        .filter(|v| v.truthy())
        .map(py_str)
        .unwrap_or_else(|| "?".into());
    let mut parts = vec![
        if playing { "play" } else { "edit" }.to_string(),
        format!("scene={scene}"),
        format!("compiling={}", if compiling { "yes" } else { "no" }),
    ];
    if playing {
        parts.push("agent=none".into());
    }
    parts.join(" ")
}

fn run_shot(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let data = call_agent_data(session, ctx, "shot", params, None)?;
    let encoded = py_get(&data, "base64")?.map(py_str).unwrap_or_default();
    let image = util::b64decode_strict(&encoded)
        .map_err(|e| UcliError::new(format!("the agent sent an unreadable image ({e})"), EXIT_FAILED))?;
    if image.is_empty() {
        return Err(UcliError::new("the agent sent an empty image", EXIT_FAILED));
    }
    let path = write_shot(&image, ".jpg").map_err(|e| os_crash(&e))?;
    let width = py_get(&data, "width")?.cloned().unwrap_or(Value::Null);
    let height = py_get(&data, "height")?.cloned().unwrap_or(Value::Null);
    let shown = py_path(&path);
    let mut info = Map::new();
    info.insert("path".into(), Value::Str(shown.clone()));
    info.insert("width".into(), width.clone());
    info.insert("height".into(), height.clone());
    info.insert("bytes".into(), Value::Int(image.len() as i64));
    Ok(CmdResult::ok(format!("{shown} {}x{} {}", py_str(&width), py_str(&height), image.len()), Value::Dict(info)))
}

/// `<temp>/ucli/shots/<yyyyMMdd-HHmmss>.jpg`; a second shot within the same second gets a `-N` suffix.
pub fn write_shot(image: &[u8], extension: &str) -> std::io::Result<PathBuf> {
    let folder = util::temp_dir().join("ucli").join("shots");
    std::fs::create_dir_all(&folder)?;
    let stamp = util::local_timestamp();
    let mut path = folder.join(format!("{stamp}{extension}"));
    let mut counter = 1;
    while path.exists() {
        path = folder.join(format!("{stamp}-{counter}{extension}"));
        counter += 1;
    }
    std::fs::write(&path, image)?;
    Ok(path)
}

fn run_rec_start(session: &mut Session, ctx: &Context) -> Handled {
    let reply = call_agent(session, ctx, "rec_start", &Map::new(), None)?;
    let message = reply.get("message").filter(|m| m.truthy()).map(py_str).unwrap_or_else(|| "recording".into());
    Ok(CmdResult::ok(message, Value::Null))
}

fn run_rec_stop(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let data = call_agent_data(session, ctx, "rec_stop", &Map::new(), None)?;
    let script = get_str(&data, "script")?;
    let Some(target) = params.get("output").filter(|t| !t.is_null()) else {
        let trimmed = script.trim_end_matches('\n');
        let text = if trimmed.is_empty() { "# no taps recorded".to_string() } else { trimmed.to_string() };
        return Ok(CmdResult::ok(text, data));
    };
    let target = py_str(target);
    util::write_text(Path::new(&target), &script)
        .map_err(|e| UcliError::new(format!("cannot write {target}: {}", util::strerror(&e)), EXIT_FAILED))?;
    let lines = py_get(&data, "lines")?.map(py_str).unwrap_or_else(|| "0".into());
    Ok(CmdResult::ok(format!("saved {lines} lines to {target}"), data))
}

// ---- snap / diff ----------------------------------------------------------------------------------------

const DEFAULT_SNAP: &str = "last";

fn validate_snap_name(name: &str) -> Result<String, UcliError> {
    let ok = !name.is_empty()
        && name.chars().all(|c| c.is_ascii_alphanumeric() || c == '_' || c == '.' || c == '-')
        && !name.starts_with('.');
    if !ok {
        return Err(usage_error(format!("invalid snap name '{name}': use letters, digits, '_', '-' and '.'")));
    }
    Ok(name.to_string())
}

fn snap_name(params: &Map) -> Result<String, UcliError> {
    let name = params.get("name").filter(|n| n.truthy()).map(py_str).unwrap_or_else(|| DEFAULT_SNAP.into());
    validate_snap_name(&name)
}

fn snap_hash(ctx: &Context) -> Result<String, UcliError> {
    let Some(root) = &ctx.project_root else {
        return Err(usage_error("snap/diff need a Unity project (run inside one or pass --project)"));
    };
    Ok(crate::project::project_hash(&crate::project::data_path(root)))
}

fn snap_path(hash: &str, name: &str) -> Result<PathBuf, UcliError> {
    Ok(crate::discovery::state_dir().join("snaps").join(hash).join(format!("{}.txt", validate_snap_name(name)?)))
}

fn current_ui_text(session: &mut Session, ctx: &Context) -> Result<String, UcliError> {
    let data = call_agent_data(session, ctx, "ui", &Map::new(), None)?;
    get_str(&data, "text")
}

fn run_snap(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let name = snap_name(params)?;
    let ui_text = current_ui_text(session, ctx)?;
    let request = with_here_fields(ctx, &Map::new());
    let here = call_agent_data(session, ctx, "here", &request, None)?;
    let hash = snap_hash(ctx)?;
    let text = format!("# {}\n{ui_text}\n", get_str(&here, "here")?);
    let path = snap_path(&hash, &name)?;
    std::fs::create_dir_all(path.parent().unwrap()).map_err(|e| os_crash(&e))?;
    let temp = path.with_file_name(format!("{name}.txt.tmp"));
    util::write_text(&temp, &text).map_err(|e| os_crash(&e))?;
    std::fs::rename(&temp, &path).map_err(|e| os_crash(&e))?;
    Ok(CmdResult::ok(format!("saved snap '{name}' ({} lines)", py_splitlines(&ui_text).len()), Value::Null))
}

fn run_diff(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let name = snap_name(params)?;
    let hash = snap_hash(ctx)?;
    let stored = match util::read_text(&snap_path(&hash, &name)?, false) {
        Ok(text) => text,
        Err(ReadError::Io(_)) => {
            let hint = if name == DEFAULT_SNAP { "ucli snap".to_string() } else { format!("ucli snap {name}") };
            return Err(UcliError::new(format!("no snap '{name}' (run: {hint})"), EXIT_FAILED));
        }
        Err(ReadError::Decode(m)) => return Err(crash("UnicodeDecodeError", m)),
    };
    let exact = params.get("exact").map(Value::truthy).unwrap_or(false);
    let current = current_ui_text(session, ctx)?;
    let changes = crate::difflib::ndiff_changes(&normalize(&stored, exact), &normalize(&current, exact));
    let pick = |sign: char| -> Vec<Value> {
        changes.iter().filter(|c| c.starts_with(sign)).map(|c| Value::Str(c.chars().skip(2).collect())).collect()
    };
    let (added, removed) = (pick('+'), pick('-'));
    let summary = format!("diff vs '{name}': +{} -{}", added.len(), removed.len());
    let mut data = Map::new();
    data.insert("added".into(), Value::List(added));
    data.insert("removed".into(), Value::List(removed));
    if changes.is_empty() {
        return Ok(CmdResult::ok(format!("no changes vs '{name}'"), Value::Dict(data)));
    }
    let mut lines = vec![summary];
    lines.extend(changes);
    Ok(CmdResult::ok(lines.join("\n"), Value::Dict(data)))
}

/// snaps.normalize: header comments dropped; unless `exact`, `#id ` prefixes and ` (x,y)` coordinates too.
fn normalize(text: &str, exact: bool) -> Vec<String> {
    let lines: Vec<String> = py_splitlines(text).into_iter().filter(|l| !l.starts_with("# ")).collect();
    if exact {
        return lines;
    }
    lines.iter().map(|l| strip_coordinates(&strip_id(l))).collect()
}

/// `^#\d+ ` removed.
fn strip_id(line: &str) -> String {
    if let Some(rest) = line.strip_prefix('#') {
        let digits = rest.chars().take_while(|c| c.is_ascii_digit()).count();
        if digits > 0 && rest[digits..].starts_with(' ') {
            return rest[digits + 1..].to_string();
        }
    }
    line.to_string()
}

/// ` \(-?\d+,-?\d+\)(?=$| off| blocked by)` removed wherever it occurs.
fn strip_coordinates(line: &str) -> String {
    let chars: Vec<char> = line.chars().collect();
    let mut out = String::new();
    let mut i = 0;
    while i < chars.len() {
        if let Some(end) = coordinates_at(&chars, i) {
            let rest: String = chars[end..].iter().collect();
            if rest.is_empty() || rest.starts_with(" off") || rest.starts_with(" blocked by") {
                i = end;
                continue;
            }
        }
        out.push(chars[i]);
        i += 1;
    }
    out
}

fn coordinates_at(chars: &[char], start: usize) -> Option<usize> {
    let mut i = start;
    let expect = |i: usize, c: char| chars.get(i) == Some(&c);
    if !expect(i, ' ') || !expect(i + 1, '(') {
        return None;
    }
    i += 2;
    for closing in [',', ')'] {
        if expect(i, '-') {
            i += 1;
        }
        let digits = chars[i.min(chars.len())..].iter().take_while(|c| c.is_ascii_digit()).count();
        if digits == 0 || !expect(i + digits, closing) {
            return None;
        }
        i += digits + 1;
    }
    Some(i)
}

// ---- snip -------------------------------------------------------------------------------------------------

struct Snippet {
    name: String,
    scope: &'static str,
    path: PathBuf,
}

fn snippet_folder(scope: &str, root: Option<&Path>) -> PathBuf {
    match (scope, root) {
        ("project", Some(root)) => root.join(".ucli").join("snippets"),
        _ => crate::discovery::state_dir().join("snippets"),
    }
}

fn list_snippets(root: Option<&Path>) -> Vec<Snippet> {
    let scopes: &[&'static str] = if root.is_some() { &["project", "user"] } else { &["user"] };
    let mut found: Vec<Snippet> = Vec::new();
    for scope in scopes {
        let folder = snippet_folder(scope, root);
        let Ok(entries) = std::fs::read_dir(&folder) else { continue };
        let mut names: Vec<String> = entries.filter_map(|e| e.ok()).map(|e| e.file_name().to_string_lossy().into_owned()).collect();
        names.sort();
        for file in names {
            let matches = if cfg!(windows) { file.to_lowercase().ends_with(".cs") } else { file.ends_with(".cs") };
            if !matches {
                continue;
            }
            let stem = match file.rfind('.') {
                Some(0) | None => file.clone(),
                Some(dot) => file[..dot].to_string(),
            };
            if !found.iter().any(|s| s.name == stem) {
                found.push(Snippet { name: stem, scope, path: folder.join(&file) });
            }
        }
    }
    found.sort_by(|a, b| a.name.cmp(&b.name));
    found
}

fn no_snippet(name: &str) -> UcliError {
    UcliError::new(format!("no snippet '{name}' (see: ucli snip ls)"), EXIT_FAILED)
}

fn name_param(params: &Map) -> String {
    params.get("name").map(py_str).unwrap_or_default()
}

fn run_snip_save(ctx: &Context, params: &Map) -> Handled {
    let code = params.get("code").filter(|c| c.truthy());
    let file = params.get("file").filter(|f| f.truthy());
    if code.is_some() == file.is_some() {
        return Err(usage_error("give the snippet body with exactly one of --code CODE or -f FILE"));
    }
    let body = match (code, file) {
        (Some(code), _) => py_str(code),
        (_, Some(file)) => {
            let file = py_str(file);
            match util::read_text(Path::new(&file), true) {
                Ok(text) => text,
                Err(ReadError::Io(e)) => return Err(usage_error(format!("cannot read {file}: {}", util::strerror(&e)))),
                Err(ReadError::Decode(m)) => return Err(crash("UnicodeDecodeError", m)),
            }
        }
        _ => unreachable!(),
    };
    let user = params.get("user").map(Value::truthy).unwrap_or(false) || ctx.project_root.is_none();
    let scope = if user { "user" } else { "project" };
    let name = name_param(params);
    let bare = name.strip_suffix('\n').unwrap_or(&name);
    let valid = bare.chars().next().map_or(false, |c| c.is_ascii_alphanumeric())
        && bare.chars().all(|c| c.is_ascii_alphanumeric() || c == '_' || c == '-');
    if !valid {
        return Err(usage_error(format!("snippet name '{name}' must be letters, digits, '-' or '_'")));
    }
    let folder = snippet_folder(scope, ctx.project_root.as_deref());
    std::fs::create_dir_all(&folder).map_err(|e| os_crash(&e))?;
    util::write_text(&folder.join(format!("{name}.cs")), &body).map_err(|e| os_crash(&e))?;
    Ok(CmdResult::ok(format!("saved {name} ({scope})"), Value::Null))
}

fn run_snip_ls(ctx: &Context) -> Handled {
    let found = list_snippets(ctx.project_root.as_deref());
    let text = found.iter().map(|s| format!("{} [{}]", s.name, s.scope)).collect::<Vec<_>>().join("\n");
    let data = found
        .iter()
        .map(|s| {
            let mut m = Map::new();
            m.insert("name".into(), Value::Str(s.name.clone()));
            m.insert("scope".into(), Value::Str(s.scope.into()));
            m.insert("path".into(), Value::Str(py_path(&s.path)));
            Value::Dict(m)
        })
        .collect();
    Ok(CmdResult::ok(if text.is_empty() { "no snippets".to_string() } else { text }, Value::List(data)))
}

fn run_snippet(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let name = name_param(params);
    let mut variables = Map::new();
    for (k, v) in params.iter() {
        if k != "name" {
            variables.insert(k.clone(), v.clone());
        }
    }
    let snippet = list_snippets(ctx.project_root.as_deref()).into_iter().find(|s| s.name == name).ok_or_else(|| no_snippet(&name))?;
    let body = match util::read_text(&snippet.path, true) {
        Ok(text) => text,
        Err(ReadError::Io(e)) => return Err(os_crash(&e)),
        Err(ReadError::Decode(m)) => return Err(crash("UnicodeDecodeError", m)),
    };
    let body = render_snippet(&body, &variables)?;
    let mut exec_params = Map::new();
    exec_params.insert("code".into(), Value::Str(body));
    crate::handlers::run_exec(session, ctx, &exec_params)
}

/// `{{ name }}` placeholders: (start, end, name) of each match, left to right.
fn placeholders(body: &str) -> Vec<(usize, usize, String)> {
    let chars: Vec<(usize, char)> = body.char_indices().collect();
    let mut found = Vec::new();
    let mut i = 0;
    while i + 1 < chars.len() {
        if chars[i].1 == '{' && chars[i + 1].1 == '{' {
            let mut j = i + 2;
            while j < chars.len() && py_isspace(chars[j].1) {
                j += 1;
            }
            let name_start = j;
            if j < chars.len() && (chars[j].1.is_ascii_alphabetic() || chars[j].1 == '_') {
                j += 1;
                while j < chars.len() && (chars[j].1.is_ascii_alphanumeric() || chars[j].1 == '_') {
                    j += 1;
                }
                let name: String = chars[name_start..j].iter().map(|(_, c)| c).collect();
                while j < chars.len() && py_isspace(chars[j].1) {
                    j += 1;
                }
                if j + 1 < chars.len() && chars[j].1 == '}' && chars[j + 1].1 == '}' {
                    let end = if j + 2 < chars.len() { chars[j + 2].0 } else { body.len() };
                    found.push((chars[i].0, end, name));
                    i = j + 2;
                    continue;
                }
            }
        }
        i += 1;
    }
    found
}

fn render_snippet(body: &str, variables: &Map) -> Result<String, UcliError> {
    let found = placeholders(body);
    let mut missing: Vec<String> = found.iter().map(|f| f.2.clone()).filter(|n| !variables.contains_key(n)).collect();
    missing.sort();
    missing.dedup();
    if !missing.is_empty() {
        return Err(usage_error(format!("snippet needs: {} (pass them as name=value)", missing.join(", "))));
    }
    let mut out = String::new();
    let mut last = 0;
    for (start, end, name) in found {
        out.push_str(&body[last..start]);
        match variables.get(&name).unwrap() {
            Value::Str(s) => out.push_str(s),
            other => out.push_str(&json::dumps(other, true)),
        }
        last = end;
    }
    out.push_str(&body[last..]);
    Ok(out)
}

fn run_snip_rm(ctx: &Context, params: &Map) -> Handled {
    let name = name_param(params);
    let snippet = list_snippets(ctx.project_root.as_deref()).into_iter().find(|s| s.name == name).ok_or_else(|| no_snippet(&name))?;
    std::fs::remove_file(&snippet.path).map_err(|e| os_crash(&e))?;
    Ok(CmdResult::ok(format!("removed {name}"), Value::Null))
}
