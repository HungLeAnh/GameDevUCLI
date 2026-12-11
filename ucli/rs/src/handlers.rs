//! The Editor-side handler specs (slice 2): scene tree, go find, go match, comp ensure, console, refresh,
//! test run / job, exec, missing. Each is the Python handler of the same name, step for step; the Python is the spec.

use crate::context::{
    crash, usage_error, CmdResult, Context, PeerError, PeerKind, UcliError, EXIT_COMPILE_ERRORS, EXIT_FAILED,
    EXIT_TESTS_FAILED, EXIT_TIMEOUT,
};
use crate::json::{self, fmt_g, py_str, Map, Value};
use crate::output::{
    format_result, is_failed_run, is_idle, py_get, py_index, py_iter, py_iter_or_empty, py_type_name, render,
    unique_compile_errors,
};
use crate::registry::{template, Spec};
use crate::runner::{self, call_tool, pending_of, Session};
use std::time::{Duration, Instant};

type Handled = Result<CmdResult, UcliError>;

const HANDLERS: [&str; 10] = [
    "run_tree", "run_find", "run_match", "run_ensure", "run_console", "run_refresh", "run_tests", "show_job", "run_exec",
    "run_missing",
];

/// Whether this module runs the Python handler `module.function`.
pub fn handles(handler: &str) -> bool {
    !handler.is_empty() && HANDLERS.contains(&handler.rsplit('.').next().unwrap_or(handler))
}

/// Runs the handler a spec names; None when that handler is not ported yet.
pub fn run(session: &mut Session, ctx: &Context, spec: &Spec, params: &Map) -> Option<Handled> {
    let handler = spec.handler.as_deref()?;
    let name = handler.rsplit('.').next().unwrap_or(handler);
    Some(match name {
        "run_tree" => run_tree(session, ctx, params),
        "run_find" => run_find(session, ctx, params),
        "run_match" => run_match(session, ctx, params),
        "run_ensure" => run_ensure(session, ctx, params),
        "run_console" => run_console(session, ctx, spec, params),
        "run_refresh" => run_refresh(session, ctx, params),
        "run_tests" => run_tests(session, ctx, params),
        "show_job" => show_job(session, ctx, params),
        "run_exec" => run_exec(session, ctx, params),
        "run_missing" => run_missing(session, ctx, params),
        _ => return None,
    })
}

fn tool(session: &mut Session, ctx: &Context, wire_type: &str, params: &Map) -> Result<Map, UcliError> {
    call_tool(session, ctx, &Value::Str(wire_type.into()), params, true)
}

/// `call_tool(...).get("data") or default`
fn data_or(result: &Map, default: Value) -> Value {
    result.get("data").filter(|d| d.truthy()).cloned().unwrap_or(default)
}

fn empty_dict() -> Value {
    Value::Dict(Map::new())
}

fn map_of(pairs: Vec<(&str, Value)>) -> Map {
    let mut map = Map::new();
    for (k, v) in pairs {
        map.insert(k.to_string(), v);
    }
    map
}

fn param<'a>(params: &'a Map, key: &str) -> Option<&'a Value> {
    params.get(key)
}

fn truthy_param(params: &Map, key: &str) -> bool {
    params.get(key).map(Value::truthy).unwrap_or(false)
}

fn required_param<'a>(params: &'a Map, key: &str) -> Result<&'a Value, UcliError> {
    params.get(key).ok_or_else(|| crash("KeyError", json::repr_str(key)))
}

fn tuning_seconds(name: &str, default: f64) -> f64 {
    std::env::var(name).ok().and_then(|v| v.trim().parse::<f64>().ok()).unwrap_or(default)
}

fn sleep_seconds(seconds: f64) {
    if seconds > 0.0 {
        std::thread::sleep(Duration::from_secs_f64(seconds));
    }
}

// ---- scene tree ------------------------------------------------------------------------------------------

const DEFAULT_TREE_DEPTH: i64 = 2;
const HIERARCHY_PAGE_SIZE: i64 = 200;

fn run_tree(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let depth = match param(params, "depth").filter(|d| d.truthy()) {
        None => DEFAULT_TREE_DEPTH,
        Some(Value::Int(n)) => *n,
        Some(Value::Bool(b)) => i64::from(*b),
        Some(Value::Float(f)) => f.trunc() as i64,
        Some(Value::Str(s)) => match crate::args::py_int(s) {
            Some(Value::Int(n)) => n,
            _ => {
                return Err(crash("ValueError", format!("invalid literal for int() with base 10: {}", json::repr_str(s))))
            }
        },
        Some(other) => {
            return Err(crash(
                "TypeError",
                format!(
                    "int() argument must be a string, a bytes-like object or a real number, not '{}'",
                    py_type_name(other)
                ),
            ))
        }
    };
    let mut request = map_of(vec![("depth", Value::Int(depth.max(1))), ("pageSize", Value::Int(HIERARCHY_PAGE_SIZE))]);
    if let Some(root) = param(params, "root").filter(|r| r.truthy()) {
        request.insert("root".into(), root.clone());
    }
    let page = data_or(&tool(session, ctx, "scene.hierarchy", &request)?, empty_dict());
    let mut nodes = Vec::new();
    for item in py_iter_or_empty(py_get(&page, "nodes")?)? {
        nodes.push(tree_node(&item)?);
    }
    if py_get(&page, "truncated")?.map(Value::truthy).unwrap_or(false) {
        let total = py_get(&page, "total")?.cloned().unwrap_or(Value::Int(0));
        let hidden = crate::output::py_sub(&total, &Value::Int(nodes.len() as i64))?;
        nodes.push(Value::Dict(map_of(vec![
            ("name", Value::Str(format!("… +{} more", py_str(&hidden)))),
            ("_marker", Value::Bool(true)),
        ])));
    }
    let nodes = Value::List(nodes);
    Ok(CmdResult::ok(format_result("tree", &nodes, ctx)?, nodes))
}

fn tree_node(item: &Value) -> Result<Value, UcliError> {
    let get = |key: &str| -> Result<Value, UcliError> { Ok(py_get(item, key)?.cloned().unwrap_or(Value::Null)) };
    let mut children = Vec::new();
    for child in py_iter_or_empty(py_get(item, "children")?)? {
        children.push(tree_node(&child)?);
    }
    let mut node = map_of(vec![
        ("name", get("name")?),
        ("components", get("componentTypes")?),
        ("active", py_get(item, "activeSelf")?.cloned().unwrap_or(Value::Bool(true))),
        ("_id", get("instanceID")?),
        ("_child_count", py_get(item, "childCount")?.cloned().unwrap_or(Value::Int(0))),
        ("children", Value::List(children)),
    ]);
    if let Some(more) = py_get(item, "moreChildren")?.filter(|m| m.truthy()) {
        node.insert("more".into(), more.clone());
    }
    Ok(Value::Dict(node))
}

// ---- go find ---------------------------------------------------------------------------------------------

const MAX_FIND_PAGE: i64 = 500;

fn run_find(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let page_size = match ctx.limit {
        Some(limit) if limit > 0 => limit,
        _ => 50,
    }
    .min(MAX_FIND_PAGE);
    let by = param(params, "by").filter(|b| b.truthy()).map(py_str).unwrap_or_else(|| "name".into());
    let search = map_of(vec![
        ("searchMethod", Value::Str(format!("by_{by}"))),
        ("searchTerm", required_param(params, "term")?.clone()),
        ("includeInactive", Value::Bool(truthy_param(params, "inactive"))),
        ("pageSize", Value::Int(page_size)),
    ]);
    let found = data_or(&tool(session, ctx, "go.find", &search)?, empty_dict());
    let objects: Vec<Value> =
        py_iter_or_empty(py_get(&found, "objects")?)?.into_iter().filter(Value::truthy).collect();
    let objects = Value::List(objects);
    let count = match &objects {
        Value::List(items) => items.len() as i64,
        _ => 0,
    };
    let mut text = if count > 0 { format_result("go_list", &objects, ctx)? } else { "no matches".into() };
    let total = py_get(&found, "totalCount")?.cloned().unwrap_or(Value::Int(count));
    let hidden = crate::output::py_sub(&total, &Value::Int(count))?;
    let positive = match &hidden {
        Value::Int(n) => *n > 0,
        Value::Float(f) => *f > 0.0,
        _ => false,
    };
    if positive {
        text += &format!("\n… +{} more (--limit)", py_str(&hidden));
    }
    Ok(CmdResult::ok(text, objects))
}

// ---- go match / comp ensure (scenebulk.py) ----------------------------------------------------------------

/// `Enemy_*` -> `^Enemy_.*$`. Case-sensitive; `*` any run, `?` one character, everything else literal.
fn glob_regex(pattern: &str) -> String {
    let mut out = String::from("^");
    for c in pattern.chars() {
        match c {
            '*' => out.push_str(".*"),
            '?' => out.push('.'),
            c => out.push_str(&re_escape(&c.to_string())),
        }
    }
    out.push('$');
    out
}

/// Python's `re.escape`: a backslash before `()[]{}?*+-|^$\.&~#` and whitespace characters.
fn re_escape(text: &str) -> String {
    let mut out = String::new();
    for c in text.chars() {
        if "()[]{}?*+-|^$\\.&~# \t\n\r\u{b}\u{c}".contains(c) {
            out.push('\\');
        }
        out.push(c);
    }
    out
}

/// A C# verbatim string literal holding `text`.
fn cs_string(text: &str) -> String {
    format!("@\"{}\"", text.replace('"', "\"\""))
}

fn prelude(scene: Option<&str>, pattern: &str, inactive: bool) -> String {
    template("scenebulk_prelude")
        .replace("__SCENE__", &cs_string(scene.unwrap_or("")))
        .replace("__REGEX__", &cs_string(&glob_regex(pattern)))
        .replace("__INACTIVE__", if inactive { "true" } else { "false" })
}

/// A str param (or its absence) for the generated C#; other JSON types are what `str.replace` would refuse.
fn text_param(params: &Map, key: &str) -> Result<Option<String>, UcliError> {
    match params.get(key) {
        None | Some(Value::Null) => Ok(None),
        Some(Value::Str(s)) if s.is_empty() => Ok(None),
        Some(Value::Str(s)) => Ok(Some(s.clone())),
        Some(other) if !other.truthy() => Ok(None),
        Some(other) => Err(no_replace(other)),
    }
}

fn no_replace(value: &Value) -> UcliError {
    crate::output::no_attribute(value, "replace")
}

fn required_text(params: &Map, key: &str) -> Result<String, UcliError> {
    match required_param(params, key)? {
        Value::Str(s) => Ok(s.clone()),
        other => Err(crash("TypeError", format!("'{}' object is not iterable", py_type_name(other)))),
    }
}

/// Run generated C# through `exec`; the C# answers JSON: `{"error": ...}` or the command's data.
fn scenebulk_call(session: &mut Session, ctx: &Context, code: String) -> Result<Value, UcliError> {
    let request = map_of(vec![("code", Value::Str(code)), ("safety_checks", Value::Bool(true))]);
    let data = data_or(&tool(session, ctx, "exec", &request)?, empty_dict());
    let value = match &data {
        Value::Dict(map) => map.get("result").cloned().unwrap_or(Value::Null),
        other => other.clone(),
    };
    let parsed = match &value {
        Value::Str(text) => json::loads(text).map_err(|_| {
            let head: String = text.chars().take(200).collect();
            UcliError::new(format!("unexpected reply from the Editor: {head}"), EXIT_FAILED)
        })?,
        other => other.clone(),
    };
    if let Value::Dict(map) = &parsed {
        if let Some(error) = map.get("error").filter(|e| e.truthy()) {
            return Err(UcliError::new(py_str(error), EXIT_FAILED));
        }
    }
    Ok(parsed)
}

fn run_match(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let pattern = required_text(params, "pattern")?;
    let code = prelude(text_param(params, "scene")?.as_deref(), &pattern, truthy_param(params, "inactive"))
        + &template("scenebulk_match")
            .replace("__HAS__", &cs_string(&text_param(params, "has")?.unwrap_or_default()))
            .replace("__MISSING__", &cs_string(&text_param(params, "missing")?.unwrap_or_default()));
    let objects = scenebulk_call(session, ctx, code)?;
    let objects = if objects.truthy() { objects } else { Value::List(Vec::new()) };
    let text = if objects.truthy() { format_result("go_list", &objects, ctx)? } else { "no matches".into() };
    Ok(CmdResult::ok(text, objects))
}

fn run_ensure(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let type_name = required_text(params, "type")?;
    let pattern = required_text(params, "match")?;
    let sets = match params.get("set").filter(|s| s.truthy()) {
        None => Map::new(),
        Some(Value::Dict(map)) => map.clone(),
        Some(other) => return Err(crate::output::no_attribute(other, "items")),
    };
    let mut names = Vec::new();
    let mut values = Vec::new();
    for (key, value) in sets.iter() {
        if matches!(value, Value::Dict(_)) {
            return Err(UcliError::new(
                format!("--set {key}: comp ensure sets plain fields only (no dotted names)"),
                EXIT_FAILED,
            ));
        }
        names.push(cs_string(key));
        let text = match value {
            Value::Str(s) => s.clone(),
            other => json::dumps(other, true),
        };
        values.push(cs_string(&text));
    }
    let code = prelude(text_param(params, "scene")?.as_deref(), &pattern, truthy_param(params, "inactive"))
        + &template("scenebulk_ensure")
            .replace("__TYPE__", &cs_string(&type_name))
            .replace("__SAVE__", if truthy_param(params, "save") { "true" } else { "false" })
            .replace("__SET_NAMES__", &names.join(", "))
            .replace("__SET_VALUES__", &values.join(", "));
    let data = scenebulk_call(session, ctx, code)?;
    let mut lines = Vec::new();
    let objects = py_get(&data, "objects")?.cloned().unwrap_or(Value::List(Vec::new()));
    for line in py_iter(&objects)? {
        lines.push(format!("/{}", py_str(&line)));
    }
    let field = |key: &str| -> Result<String, UcliError> { Ok(py_str(py_index(&data, key)?)) };
    let mut summary = format!(
        "{} matched: {} added, {} updated, {} skipped; ",
        field("matched")?,
        field("added")?,
        field("updated")?,
        field("skipped")?
    );
    summary += &if py_index(&data, "saved")?.truthy() { format!("saved {}", field("scene")?) } else { "not saved".into() };
    if let Some(note) = py_get(&data, "note")?.filter(|n| n.truthy()) {
        summary += &format!(" ({})", py_str(note));
    }
    lines.push(summary);
    Ok(CmdResult::ok(lines.join("\n"), data))
}

// ---- console ---------------------------------------------------------------------------------------------

const CLEARED_NOTICE: &str = "(console was cleared)";

fn run_console(session: &mut Session, ctx: &Context, spec: &Spec, params: &Map) -> Handled {
    let mut params = params.clone();
    let wants_new = params.remove("new").map(|v| v.truthy()).unwrap_or(false);
    if wants_new {
        return read_new(session, ctx, spec, &params);
    }
    runner::run_bridge_spec(session, ctx, spec, &params)
}

fn cursor_key(ctx: &Context) -> String {
    let owner = match &ctx.project_root {
        Some(root) => crate::project::project_hash(&crate::project::data_path(root)),
        None => "default".into(),
    };
    format!("console_cursor_{owner}")
}

/// Entries logged since the last `--new` call. A console that shrank was cleared: read it from the start.
fn read_new(session: &mut Session, ctx: &Context, spec: &Spec, params: &Map) -> Handled {
    let key = cursor_key(ctx);
    let stored = crate::state::load_json(&key).unwrap_or(Value::Int(0));
    let cursor = py_int_of(&stored)?;
    let types = params
        .get("types")
        .filter(|t| t.truthy())
        .cloned()
        .or_else(|| spec.fixed.get("types").cloned())
        .unwrap_or(Value::Null);
    let grep = params.get("filterText").cloned().unwrap_or(Value::Null);
    let request = |from: i64| {
        let mut request = Map::new();
        for (k, v) in [("types", types.clone()), ("grep", grep.clone()), ("from", Value::Int(from))] {
            if !v.is_null() {
                request.insert(k.into(), v);
            }
        }
        request
    };
    let mut data = data_or(&tool(session, ctx, "console.read", &request(cursor))?, empty_dict());
    let mut notice = String::new();
    let count = py_index(&data, "count")?.clone();
    if lt(&count, cursor)? {
        notice = format!("{CLEARED_NOTICE}\n");
        data = data_or(&tool(session, ctx, "console.read", &request(0))?, empty_dict());
    }
    let count = py_index(&data, "count")?.clone();
    crate::state::save_json(&key, &count)?;
    let mut entries = Vec::new();
    for entry in py_iter(py_index(&data, "entries")?)? {
        entries.push(Value::Dict(map_of(vec![
            ("type", py_index(&entry, "type")?.clone()),
            ("message", py_index(&entry, "msg")?.clone()),
            ("file", py_get(&entry, "file")?.cloned().unwrap_or(Value::Str(String::new()))),
            ("line", py_get(&entry, "line")?.cloned().unwrap_or(Value::Int(0))),
        ])));
    }
    let entries = Value::List(entries);
    let text = format_result("console", &entries, ctx)?;
    let text = if text.is_empty() { "no new entries".to_string() } else { text };
    Ok(CmdResult::ok(notice + &text, entries))
}

/// `int(value)` for a stored cursor.
fn py_int_of(value: &Value) -> Result<i64, UcliError> {
    match value {
        Value::Int(n) => Ok(*n),
        Value::Bool(b) => Ok(i64::from(*b)),
        Value::Float(f) if f.is_finite() => Ok(f.trunc() as i64),
        Value::Str(s) => match crate::args::py_int(s) {
            Some(Value::Int(n)) => Ok(n),
            _ => Err(crash("ValueError", format!("invalid literal for int() with base 10: {}", json::repr_str(s)))),
        },
        other => Err(crash(
            "TypeError",
            format!("int() argument must be a string, a bytes-like object or a real number, not '{}'", py_type_name(other)),
        )),
    }
}

/// `value < cursor` for a decoded count.
fn lt(value: &Value, cursor: i64) -> Result<bool, UcliError> {
    match value {
        Value::Int(n) => Ok(*n < cursor),
        Value::Bool(b) => Ok(i64::from(*b) < cursor),
        Value::Float(f) => Ok(*f < cursor as f64),
        other => Err(crash(
            "TypeError",
            format!("'<' not supported between instances of '{}' and 'int'", py_type_name(other)),
        )),
    }
}

// ---- refresh ---------------------------------------------------------------------------------------------

const READY_POLLS_REQUIRED: u32 = 4;

fn run_refresh(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let mut tool_params = Map::new();
    for (k, v) in params.iter() {
        if matches!(k.as_str(), "mode" | "scope" | "compile") {
            tool_params.insert(k.clone(), v.clone());
        }
    }
    let reply = tool(session, ctx, "refresh", &tool_params)?;
    if !truthy_param(params, "wait") {
        let data = data_or(&reply, empty_dict());
        let state = py_get(&data, "resulting_state")?.map(py_str).unwrap_or_else(|| "idle".into());
        return Ok(CmdResult::ok(format!("refresh requested ({state})"), reply.get("data").cloned().unwrap_or(Value::Null)));
    }
    wait_until_idle(session, ctx)?;
    compile_report(session, ctx)
}

/// Poll `status` until compiling, domain reload and asset import have stayed off for 4 polls in a row.
fn wait_until_idle(session: &mut Session, ctx: &Context) -> Result<(), UcliError> {
    let deadline = Instant::now() + Duration::from_secs_f64(ctx.timeout.max(0.0));
    let poll = crate::bridge::tuning().poll_interval;
    let mut idle_polls = 0;
    while idle_polls < READY_POLLS_REQUIRED {
        let state = data_or(&tool(session, ctx, "status", &Map::new())?, empty_dict());
        idle_polls = if is_idle(&state) { idle_polls + 1 } else { 0 };
        if idle_polls >= READY_POLLS_REQUIRED {
            return Ok(());
        }
        if Instant::now() >= deadline {
            let error = runner::to_ucli_error(PeerError::new(
                PeerKind::Timeout,
                format!("Unity still compiling/importing after {}s", fmt_g(ctx.timeout)),
            ));
            return Err(UcliError { kind: crate::context::ErrKind::Peer, ..error });
        }
        sleep_seconds(poll);
    }
    Ok(())
}

/// The console's `error CS` entries -> `compiled ok`, or the errors with exit 6.
fn compile_report(session: &mut Session, ctx: &Context) -> Handled {
    let request = map_of(vec![
        ("types", Value::List(vec![Value::Str("error".into())])),
        ("format", Value::Str("json".into())),
        ("filterText", Value::Str("error CS".into())),
    ]);
    let reply = tool(session, ctx, "console", &request)?;
    let entries = data_or(&reply, Value::List(Vec::new()));
    let errors = unique_compile_errors(&entries)?;
    let text = format_result("compile_errors", &entries, ctx)?;
    let data = Value::List(errors.iter().map(|e| e.to_value()).collect());
    let failed = !errors.is_empty();
    Ok(CmdResult::new(!failed, text, data, if failed { EXIT_COMPILE_ERRORS } else { 0 }))
}

// ---- test run / job --------------------------------------------------------------------------------------

const TERMINAL_STATES: [&str; 3] = ["succeeded", "failed", "cancelled"];

fn run_tests(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let mut request = Map::new();
    for (name, value) in params.iter() {
        let key = match name.as_str() {
            "mode" => "mode",
            "group" => "groupNames",
            "category" => "categoryNames",
            "assembly" => "assemblyNames",
            _ => continue,
        };
        request.insert(key.into(), value.clone());
    }
    let names = py_iter_or_empty(params.get("filter"))?;
    let groups = py_iter_or_empty(request.get("groupNames"))?;
    for (k, v) in filter_request(&names, &groups)?.iter() {
        request.insert(k.clone(), v.clone());
    }
    request.insert("includeFailedTests".into(), Value::Bool(true));
    let started = call_tool(session, ctx, &Value::Str("test.run".into()), &request, false)?;
    let from_pending = pending_of(&started).and_then(|p| p.get("job_id")).filter(|j| j.truthy()).cloned();
    let job_id = match from_pending {
        Some(id) => Some(id),
        None => {
            let data = data_or(&started, empty_dict());
            py_get(&data, "job_id")?.filter(|j| j.truthy()).cloned()
        }
    };
    let Some(job_id) = job_id else {
        return Err(UcliError::new("test.run did not return a job id", EXIT_FAILED));
    };
    let group_label = crate::output::py_join(",", &py_iter_or_empty(params.get("group"))?)?;
    let label = if !group_label.is_empty() {
        Value::Str(group_label)
    } else {
        params.get("mode").filter(|m| m.truthy()).cloned().unwrap_or_else(|| Value::Str("EditMode".into()))
    };
    follow_job(session, ctx, &job_id, label)
}

/// `--filter` names holding a `.` are exact test names; a bare name becomes a regex over the full names.
fn filter_request(names: &[Value], groups: &[Value]) -> Result<Map, UcliError> {
    let mut exact = Vec::new();
    let mut bare = Vec::new();
    for name in names {
        let Value::Str(text) = name else {
            return Err(crash("TypeError", format!("argument of type '{}' is not iterable", py_type_name(name))));
        };
        if text.contains('.') {
            exact.push(name.clone());
        } else {
            bare.push(Value::Str(format!("(^|\\.){}(\\.|\\(|$)", re_escape(text))));
        }
    }
    let mut request = Map::new();
    if !exact.is_empty() {
        request.insert("testNames".into(), Value::List(exact));
    }
    if !groups.is_empty() || !bare.is_empty() {
        request.insert("groupNames".into(), Value::List(groups.iter().cloned().chain(bare).collect()));
    }
    Ok(request)
}

fn show_job(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let job_id = required_param(params, "id")?.clone();
    follow_job(session, ctx, &job_id, Value::Str(String::new()))
}

/// Poll test.job until the job is terminal; a timeout prints the job id to resume with.
fn follow_job(session: &mut Session, ctx: &Context, job_id: &Value, label: Value) -> Handled {
    let deadline = Instant::now() + Duration::from_secs_f64(ctx.timeout.max(0.0));
    let poll = tuning_seconds("UCLI_RS_JOB_POLL_SECONDS", 1.0);
    loop {
        let request = map_of(vec![("job_id", job_id.clone()), ("includeFailedTests", Value::Bool(true))]);
        let reply = call_tool(session, ctx, &Value::Str("test.job".into()), &request, false)?;
        let job = data_or(&reply, empty_dict());
        let status = py_get(&job, "status")?.cloned();
        if let Some(Value::Str(status)) = &status {
            if TERMINAL_STATES.contains(&status.as_str()) {
                let mut labelled = match &job {
                    Value::Dict(map) => map.clone(),
                    other => return Err(crash("TypeError", format!("'{}' object is not a mapping", py_type_name(other)))),
                };
                labelled.insert("label".into(), label);
                return job_result(ctx, Value::Dict(labelled));
            }
        }
        if Instant::now() >= deadline {
            let status = status.map(|s| py_str(&s)).unwrap_or_else(|| "running".into());
            let text = format!(
                "timeout: job {} still {status} ({}); resume with: ucli test job {}",
                py_str(job_id),
                progress_text(&job)?,
                py_str(job_id)
            );
            return Ok(CmdResult::new(false, text, job, EXIT_TIMEOUT));
        }
        sleep_seconds(poll);
    }
}

fn job_result(ctx: &Context, job: Value) -> Handled {
    let text = format_result("test_summary", &job, ctx)?;
    if is_failed_run(&job) {
        return Ok(CmdResult::new(false, text, job, EXIT_TESTS_FAILED));
    }
    if job.get("status").and_then(Value::as_str) != Some("succeeded") {
        return Ok(CmdResult::new(false, text, job, EXIT_FAILED));
    }
    let result = job.get("result").filter(|r| r.truthy()).cloned().unwrap_or_else(empty_dict);
    let summary = py_get(&result, "summary")?.cloned().unwrap_or_else(empty_dict);
    let failed = py_get(&summary, "failed")?.cloned().unwrap_or(Value::Int(0));
    let failing = failed.truthy();
    Ok(CmdResult::new(!failing, text, job, if failing { EXIT_TESTS_FAILED } else { 0 }))
}

fn progress_text(job: &Value) -> Result<String, UcliError> {
    let progress = py_get(job, "progress")?.filter(|p| p.truthy()).cloned().unwrap_or_else(empty_dict);
    let completed = py_get(&progress, "completed")?.map(py_str).unwrap_or_else(|| "0".into());
    let total = py_get(&progress, "total")?.map(py_str).unwrap_or_else(|| "?".into());
    Ok(format!("{completed}/{total}"))
}

// ---- exec ------------------------------------------------------------------------------------------------

pub fn run_exec(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let code = exec_body(params.get("code"), params.get("file"))?;
    let request = map_of(vec![("code", Value::Str(code)), ("safety_checks", Value::Bool(!truthy_param(params, "unsafe")))]);
    let reply = match tool(session, ctx, "exec", &request) {
        Ok(reply) => reply,
        Err(error) => return Err(with_error_lines(error)?),
    };
    let data = data_or(&reply, empty_dict());
    let value = match &data {
        Value::Dict(map) => map.get("result").cloned().unwrap_or(Value::Null),
        other => other.clone(),
    };
    let text = match &value {
        Value::Null => String::new(),
        Value::Str(s) => s.clone(),
        other => render(other, None, None),
    };
    Ok(CmdResult::ok(text, data))
}

fn exec_body(code: Option<&Value>, file: Option<&Value>) -> Result<String, UcliError> {
    if let Some(file) = file.filter(|f| f.truthy()) {
        let path = py_str(file);
        let bytes = std::fs::read(&path).map_err(|e| usage_error(format!("cannot read {path}: {}", strerror(&e))))?;
        let bytes = bytes.strip_prefix(b"\xef\xbb\xbf").unwrap_or(&bytes);
        return match std::str::from_utf8(bytes) {
            Ok(text) => Ok(text.replace("\r\n", "\n").replace('\r', "\n")),
            Err(e) => Err(crash(
                "UnicodeDecodeError",
                format!(
                    "'utf-8' codec can't decode byte 0x{:02x} in position {}: invalid start byte",
                    bytes[e.valid_up_to()],
                    e.valid_up_to()
                ),
            )),
        };
    }
    let text = match code {
        Some(Value::Str(s)) => s.clone(),
        Some(v) if v.truthy() => py_str(v),
        _ => String::new(),
    };
    if json::py_strip(&text).is_empty() {
        return Err(usage_error("no code given (exec \"<code>\" or exec -f FILE)"));
    }
    Ok(wrap_expression(&text))
}

/// `exc.strerror` of a failed read, as Python names it.
fn strerror(error: &std::io::Error) -> String {
    match error.kind() {
        std::io::ErrorKind::NotFound => "No such file or directory".into(),
        std::io::ErrorKind::PermissionDenied => "Permission denied".into(),
        _ if cfg!(windows) && error.raw_os_error() == Some(5) => "Permission denied".into(),
        _ => crate::bridge::os_error_text(error),
    }
}

/// `1+1` -> `return 1+1;`. Code with a `;` or a whole-word `return` already is a method body.
fn wrap_expression(code: &str) -> String {
    if code.contains(';') || has_word(code, "return") {
        return code.to_string();
    }
    format!("return {};", json::py_strip(code))
}

fn has_word(text: &str, word: &str) -> bool {
    let is_word = |c: char| c.is_alphanumeric() || c == '_';
    let mut start = 0;
    while let Some(found) = text[start..].find(word) {
        let at = start + found;
        let end = at + word.len();
        let before = text[..at].chars().next_back();
        let after = text[end..].chars().next();
        if !before.map_or(false, is_word) && !after.map_or(false, is_word) {
            return true;
        }
        start = at + word.len();
    }
    false
}

/// Compilation failures carry `errors: ["Line n: msg"]`; they print as `L<n>: msg` lines.
fn with_error_lines(error: UcliError) -> Result<UcliError, UcliError> {
    let errors = match &error.data {
        Value::Dict(map) => map.get("errors").filter(|e| e.truthy()).cloned(),
        _ => None,
    };
    let Some(errors) = errors else { return Ok(error) };
    let mut details = Vec::new();
    for line in py_iter(&errors)? {
        details.push(error_line(&py_str(&line)));
    }
    Ok(UcliError { details, ..error })
}

/// `re.sub(r"^Line (\d+): (.*)$", r"L\1: \2", line)`
fn error_line(line: &str) -> String {
    let Some(rest) = line.strip_prefix("Line ") else { return line.to_string() };
    let digits: String = rest.chars().take_while(|c| c.is_ascii_digit()).collect();
    if digits.is_empty() {
        return line.to_string();
    }
    let Some(message) = rest[digits.len()..].strip_prefix(": ") else { return line.to_string() };
    // `.*$` stops at a newline; `$` may sit before one final newline
    let (body, tail) = match message.strip_suffix('\n') {
        Some(body) if !body.contains('\n') => (body, "\n"),
        _ if !message.contains('\n') => (message, ""),
        _ => return line.to_string(),
    };
    format!("L{digits}: {body}{tail}")
}

// ---- missing ---------------------------------------------------------------------------------------------

fn run_missing(session: &mut Session, ctx: &Context, params: &Map) -> Handled {
    let request = match params.get("prefabs").filter(|p| p.truthy()) {
        Some(folder) => map_of(vec![("scope", Value::Str("prefabs".into())), ("path", folder.clone())]),
        None => map_of(vec![("scope", Value::Str("scene".into()))]),
    };
    let data = data_or(&tool(session, ctx, "missing", &request)?, empty_dict());
    Ok(CmdResult::ok(format_result("item_list", &data, ctx)?, data))
}
