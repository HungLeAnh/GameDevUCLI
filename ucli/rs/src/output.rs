//! Compact text rendering and the named formatters the ported specs use (ucli/output.py, formatters.py).

use crate::context::{crash, usage_error, Context, UcliError};
use crate::json::{py_splitlines, py_str, py_strip, Map, Value};

pub const DEFAULT_LIMIT: i64 = 50;
const INDENT: &str = "  ";
const VECTOR_KEYS: [&str; 4] = ["x", "y", "z", "w"];

pub fn format_result(name: &str, data: &Value, ctx: &Context) -> Result<String, UcliError> {
    match name {
        "auto" => Ok(render(data, ctx.fields.as_deref(), ctx.limit)),
        "item_list" => item_list(data, ctx),
        "editor_state" => editor_state(data),
        "tree" => tree(data, ctx),
        "go_list" => go_list(data, ctx),
        "console" => console(data, ctx),
        "compile_errors" => compile_errors(data),
        "test_summary" => test_summary(data),
        "reflect_value" => Ok(reflect_value(data)),
        "reflect_text" => Ok(match data {
            Value::Dict(map) => map.get("text").map(py_str).unwrap_or_default(),
            other => py_str(other),
        }),
        "reflect_find" => reflect_find(data),
        _ => Err(usage_error(format!("unknown formatter '{name}'"))),
    }
}

/// One fact per line; drops nulls and empties; collapses long arrays; vectors print as (x,y,z).
pub fn render(data: &Value, fields: Option<&[String]>, limit: Option<i64>) -> String {
    if is_empty(data) {
        return String::new();
    }
    lines(&pick_fields(data, fields), line_cap(limit), 0).join("\n")
}

pub fn limit_lines(mut lines: Vec<String>, limit: Option<i64>) -> Vec<String> {
    let Some(cap) = line_cap(limit) else { return lines };
    if lines.len() <= cap {
        return lines;
    }
    let hidden = lines.len() - cap;
    lines.truncate(cap);
    lines.push(format!("… +{hidden} more (--limit)"));
    lines
}

fn line_cap(limit: Option<i64>) -> Option<usize> {
    match limit {
        None => Some(DEFAULT_LIMIT as usize),
        Some(n) if n > 0 => Some(n as usize),
        Some(_) => None,
    }
}

pub fn truncate(text: &str, max_chars: Option<i64>) -> String {
    let Some(max) = max_chars.filter(|m| *m > 0) else { return text.to_string() };
    let max = max as usize;
    let length = text.chars().count();
    if length <= max {
        return text.to_string();
    }
    let head: String = text.chars().take(max).collect();
    format!("{head}\n… truncated {} more chars (--max-chars)", length - max)
}

pub fn fmt_number(value: &Value) -> String {
    match value {
        Value::Float(f) => {
            if f.is_finite() && *f == f.trunc() && f.abs() < 1e15 {
                format!("{}", *f as i64)
            } else {
                let fixed = format!("{:.6}", f);
                fixed.trim_end_matches('0').trim_end_matches('.').to_string()
            }
        }
        other => py_str(other),
    }
}

fn fmt_vec(vector: &Map) -> String {
    let parts: Vec<String> = VECTOR_KEYS.iter().filter_map(|k| vector.get(k)).map(fmt_number).collect();
    format!("({})", parts.join(","))
}

pub fn fmt_scalar(value: &Value) -> String {
    match value {
        Value::Bool(true) => "true".into(),
        Value::Bool(false) => "false".into(),
        v if v.is_number() => fmt_number(v),
        other => py_str(other),
    }
}

fn is_vector(value: &Value) -> bool {
    let Value::Dict(map) = value else { return false };
    if !map.contains_key("x") || !map.contains_key("y") {
        return false;
    }
    if !map.keys().all(|k| VECTOR_KEYS.contains(&k.as_str())) {
        return false;
    }
    map.values().all(Value::is_number)
}

fn is_empty(value: &Value) -> bool {
    match value {
        Value::Null => true,
        Value::Str(s) => s.is_empty(),
        Value::List(l) => l.is_empty(),
        Value::Dict(m) => m.is_empty(),
        _ => false,
    }
}

fn is_inline(value: &Value) -> bool {
    match value {
        Value::Dict(_) => is_vector(value),
        Value::List(_) => false,
        Value::Str(s) => !s.contains('\n'),
        _ => true,
    }
}

fn inline(value: &Value) -> String {
    match value {
        Value::Dict(map) if is_vector(value) => fmt_vec(map),
        other => fmt_scalar(other),
    }
}

fn pick_fields(data: &Value, fields: Option<&[String]>) -> Value {
    let Some(fields) = fields.filter(|f| !f.is_empty()) else { return data.clone() };
    match data {
        Value::Dict(map) => {
            let mut picked = Map::new();
            for key in fields {
                if let Some(v) = map.get(key) {
                    picked.insert(key.clone(), v.clone());
                }
            }
            Value::Dict(picked)
        }
        Value::List(items) => Value::List(
            items
                .iter()
                .map(|item| if matches!(item, Value::Dict(_)) { pick_fields(item, Some(fields)) } else { item.clone() })
                .collect(),
        ),
        other => other.clone(),
    }
}

fn lines(value: &Value, cap: Option<usize>, depth: usize) -> Vec<String> {
    let pad = INDENT.repeat(depth);
    match value {
        Value::Dict(map) if !is_vector(value) => dict_lines(map, cap, depth),
        Value::List(items) => list_lines(items, cap, depth),
        v if is_inline(v) => vec![format!("{pad}{}", inline(v))],
        other => py_splitlines(&py_str(other)).into_iter().map(|line| format!("{pad}{line}")).collect(),
    }
}

fn dict_lines(map: &Map, cap: Option<usize>, depth: usize) -> Vec<String> {
    let pad = INDENT.repeat(depth);
    let mut out = Vec::new();
    for (key, value) in map.iter() {
        if is_empty(value) {
            continue;
        }
        if is_inline(value) {
            out.push(format!("{pad}{key}: {}", inline(value)));
        } else {
            out.push(format!("{pad}{key}:"));
            out.extend(lines(value, cap, depth + 1));
        }
    }
    out
}

fn list_lines(items: &[Value], cap: Option<usize>, depth: usize) -> Vec<String> {
    let pad = INDENT.repeat(depth);
    let mut shown: Vec<&Value> = items.iter().filter(|item| !is_empty(item)).collect();
    let mut hidden = 0;
    if let Some(cap) = cap {
        if shown.len() > cap {
            hidden = shown.len() - cap;
            shown.truncate(cap);
        }
    }
    let mut out = Vec::new();
    for item in shown {
        let entry = format!("{pad}{}", list_item(item, cap, depth));
        out.extend(entry.split('\n').map(str::to_string));
    }
    if hidden > 0 {
        out.push(format!("{pad}… +{hidden} more (--limit)"));
    }
    out
}

fn list_item(item: &Value, cap: Option<usize>, depth: usize) -> String {
    if is_inline(item) {
        return format!("- {}", inline(item));
    }
    if let Value::Dict(map) = item {
        if map.values().filter(|v| !is_empty(v)).all(is_inline) {
            let parts: Vec<String> =
                map.iter().filter(|(_, v)| !is_empty(v)).map(|(k, v)| format!("{k}={}", inline(v))).collect();
            return format!("- {}", parts.join(" "));
        }
    }
    format!("-\n{}", lines(item, cap, depth + 1).join("\n"))
}

// ---- Python object semantics the formatters lean on ---------------------------------------------------

/// The name Python gives the type of a decoded JSON value.
pub fn py_type_name(value: &Value) -> &'static str {
    match value {
        Value::Null => "NoneType",
        Value::Bool(_) => "bool",
        Value::Int(_) | Value::BigInt(_) => "int",
        Value::Float(_) => "float",
        Value::Str(_) => "str",
        Value::List(_) => "list",
        Value::Dict(_) => "dict",
    }
}

/// `for x in value`: a list's items, a dict's keys, a string's characters.
pub fn py_iter(value: &Value) -> Result<Vec<Value>, UcliError> {
    match value {
        Value::List(items) => Ok(items.clone()),
        Value::Dict(map) => Ok(map.keys().map(|k| Value::Str(k.clone())).collect()),
        Value::Str(s) => Ok(s.chars().map(|c| Value::Str(c.to_string())).collect()),
        other => Err(crash("TypeError", format!("'{}' object is not iterable", py_type_name(other)))),
    }
}

/// `value or []` then iterate.
pub fn py_iter_or_empty(value: Option<&Value>) -> Result<Vec<Value>, UcliError> {
    match value {
        Some(v) if v.truthy() => py_iter(v),
        _ => Ok(Vec::new()),
    }
}

/// `value.get(key)`: None when missing; AttributeError when `value` is not a dict.
pub fn py_get<'a>(value: &'a Value, key: &str) -> Result<Option<&'a Value>, UcliError> {
    match value {
        Value::Dict(map) => Ok(map.get(key)),
        other => Err(no_attribute(other, "get")),
    }
}

pub fn no_attribute(value: &Value, attribute: &str) -> UcliError {
    crash("AttributeError", format!("'{}' object has no attribute '{attribute}'", py_type_name(value)))
}

/// `value[key]` on a dict: KeyError when missing.
pub fn py_index<'a>(value: &'a Value, key: &str) -> Result<&'a Value, UcliError> {
    match value {
        Value::Dict(map) => map.get(key).ok_or_else(|| crash("KeyError", crate::json::repr_str(key))),
        Value::Null => Err(crash("TypeError", "'NoneType' object is not subscriptable")),
        Value::Str(_) => Err(crash("TypeError", "string indices must be integers, not 'str'")),
        Value::List(_) => Err(crash("TypeError", "list indices must be integers or slices, not str")),
        other => Err(crash("TypeError", format!("'{}' object is not subscriptable", py_type_name(other)))),
    }
}

/// `sep.join(items)`: every item must be a str.
pub fn py_join(separator: &str, items: &[Value]) -> Result<String, UcliError> {
    let mut texts = Vec::with_capacity(items.len());
    for (index, item) in items.iter().enumerate() {
        match item {
            Value::Str(s) => texts.push(s.clone()),
            other => return Err(join_type_error(index, other)),
        }
    }
    Ok(texts.join(separator))
}

fn join_type_error(index: usize, item: &Value) -> UcliError {
    crash("TypeError", format!("sequence item {index}: expected str instance, {} found", py_type_name(item)))
}

/// `a - b` for two decoded numbers (bool counts as int); TypeError otherwise.
pub fn py_sub(a: &Value, b: &Value) -> Result<Value, UcliError> {
    let as_int = |v: &Value| match v {
        Value::Int(i) => Some(*i),
        Value::Bool(b) => Some(i64::from(*b)),
        _ => None,
    };
    if let (Some(x), Some(y)) = (as_int(a), as_int(b)) {
        return Ok(Value::Int(x - y));
    }
    match (a.as_f64().filter(|_| a.is_number() || matches!(a, Value::Bool(_))),
           b.as_f64().filter(|_| b.is_number() || matches!(b, Value::Bool(_)))) {
        (Some(x), Some(y)) => Ok(Value::Float(x - y)),
        _ => Err(crash(
            "TypeError",
            format!("unsupported operand type(s) for -: '{}' and '{}'", py_type_name(a), py_type_name(b)),
        )),
    }
}

/// `round(x, 1)`: an int stays an int, a float is rounded to one decimal.
fn py_round1(value: &Value) -> Result<Value, UcliError> {
    match value {
        Value::Int(_) | Value::BigInt(_) => Ok(value.clone()),
        Value::Bool(b) => Ok(Value::Int(i64::from(*b))),
        Value::Float(f) if !f.is_finite() => Ok(value.clone()),
        Value::Float(f) => Ok(Value::Float(format!("{:.1}", f).parse::<f64>().unwrap_or(*f))),
        other => Err(crash("TypeError", format!("type {} doesn't define __round__ method", py_type_name(other)))),
    }
}

/// `str.strip()` called on a value: AttributeError unless it is a str.
fn strip_of(value: &Value) -> Result<String, UcliError> {
    match value {
        Value::Str(s) => Ok(py_strip(s).to_string()),
        other => Err(no_attribute(other, "strip")),
    }
}

// ---- formatters.py ---------------------------------------------------------------------------------------

const BORING_COMPONENTS: [&str; 2] = ["Transform", "RectTransform"];
const COMPILE_ERROR_LINES: usize = 20;

pub fn dig<'a>(data: &'a Value, path: &[&str]) -> Option<&'a Value> {
    let mut current = data;
    for part in path {
        current = current.get(part)?;
    }
    Some(current)
}

fn truthy_at(data: &Value, path: &[&str]) -> bool {
    dig(data, path).map(Value::truthy).unwrap_or(false)
}

fn yes_no(flag: bool) -> &'static str {
    if flag {
        "yes"
    } else {
        "no"
    }
}

/// `ready 2022.3.62f3 [port=N] play=yes compiling=no`; busy while compiling or importing.
pub fn editor_state_line(state: &Value, port: Option<i64>) -> Result<String, UcliError> {
    let is_compiling =
        truthy_at(state, &["compilation", "is_compiling"]) || truthy_at(state, &["compilation", "is_domain_reload_pending"]);
    let is_busy = is_compiling || truthy_at(state, &["assets", "is_updating"]);
    let version = match dig(state, &["unity", "unity_version"]).filter(|v| v.truthy()) {
        None => "?".to_string(),
        Some(Value::Str(s)) => s.clone(),
        Some(other) => return Err(join_type_error(1, other)),
    };
    let mut parts = vec![if is_busy { "busy".to_string() } else { "ready".to_string() }, version];
    if let Some(port) = port {
        parts.push(format!("port={port}"));
    }
    parts.push(format!("play={}", yes_no(truthy_at(state, &["editor", "play_mode", "is_playing"]))));
    parts.push(format!("compiling={}", yes_no(is_compiling)));
    Ok(parts.join(" "))
}

/// The idle test of refresh --wait: compiling, domain reload and asset import all off.
pub fn is_idle(state: &Value) -> bool {
    !(truthy_at(state, &["compilation", "is_compiling"])
        || truthy_at(state, &["compilation", "is_domain_reload_pending"])
        || truthy_at(state, &["assets", "is_updating"]))
}

fn editor_state(data: &Value) -> Result<String, UcliError> {
    let empty = Value::Dict(Map::new());
    let state = if matches!(data, Value::Dict(_)) { data } else { &empty };
    let line = editor_state_line(state, None)?;
    Ok(match dig(data, &["editor", "active_scene", "name"]).filter(|v| v.truthy()) {
        Some(scene) => format!("{line} scene={}", py_str(scene)),
        None => line,
    })
}

/// `{total, items:[line]}` -> the lines, noting how many the tool's own limit cut off.
fn item_list(data: &Value, ctx: &Context) -> Result<String, UcliError> {
    let mut items = py_iter_or_empty(py_get(data, "items")?)?;
    if items.is_empty() {
        return Ok("none".into());
    }
    let total = match py_get(data, "total")? {
        None => Value::Int(items.len() as i64),
        Some(Value::Int(n)) => Value::Int(*n),
        Some(Value::Bool(b)) => Value::Int(i64::from(*b)),
        Some(Value::Float(f)) if f.is_finite() => Value::Int(f.trunc() as i64),
        Some(Value::Str(s)) => match crate::args::py_int(s) {
            Some(n) => n,
            None => {
                return Err(crash(
                    "ValueError",
                    format!("invalid literal for int() with base 10: {}", crate::json::repr_str(s)),
                ))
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
    if let Value::Int(hidden) = py_sub(&total, &Value::Int(items.len() as i64))? {
        if hidden > 0 {
            items.push(Value::Str(format!("… +{hidden} more (--limit)")));
        }
    }
    py_join("\n", &limit_values(items, ctx.limit))
}

/// limit_lines over values that are not yet known to be strings (the join checks them).
fn limit_values(mut items: Vec<Value>, limit: Option<i64>) -> Vec<Value> {
    if let Some(cap) = line_cap(limit) {
        if items.len() > cap {
            let hidden = items.len() - cap;
            items.truncate(cap);
            items.push(Value::Str(format!("… +{hidden} more (--limit)")));
        }
    }
    items
}

/// The component names worth showing: everything but Transform / RectTransform, comma-joined.
fn interesting_components(names: Option<&Value>) -> Result<String, UcliError> {
    let kept: Vec<Value> = py_iter_or_empty(names)?
        .into_iter()
        .filter(|n| !matches!(n, Value::Str(s) if BORING_COMPONENTS.contains(&s.as_str())))
        .collect();
    py_join(",", &kept)
}

/// Nodes `{name, components, active, children, more}` as an indented hierarchy.
fn tree(data: &Value, ctx: &Context) -> Result<String, UcliError> {
    let mut lines = Vec::new();
    for node in py_iter_or_empty(Some(data))? {
        append_tree_lines(&node, 0, &mut lines)?;
    }
    Ok(limit_lines(lines, ctx.limit).join("\n"))
}

fn append_tree_lines(node: &Value, depth: usize, lines: &mut Vec<String>) -> Result<(), UcliError> {
    lines.push(format!("{}{}", INDENT.repeat(depth), tree_label(node)?));
    for child in py_iter_or_empty(py_get(node, "children")?)? {
        append_tree_lines(&child, depth + 1, lines)?;
    }
    if let Some(more) = py_get(node, "more")?.filter(|m| m.truthy()) {
        lines.push(format!("{}… +{} more", INDENT.repeat(depth + 1), py_str(more)));
    }
    Ok(())
}

fn tree_label(node: &Value) -> Result<String, UcliError> {
    let name = py_get(node, "name")?.cloned().unwrap_or_else(|| Value::Str("?".into()));
    let components = interesting_components(py_get(node, "components")?)?;
    let inactive = py_get(node, "active")? == Some(&Value::Bool(false));
    let mut label = match name {
        Value::Str(s) => s,
        other => {
            let message = if !components.is_empty() || inactive {
                format!("unsupported operand type(s) for +=: '{}' and 'str'", py_type_name(&other))
            } else {
                format!("can only concatenate str (not \"{}\") to str", py_type_name(&other))
            };
            return Err(crash("TypeError", message));
        }
    };
    if !components.is_empty() {
        label += &format!(" [{components}]");
    }
    if inactive {
        label += " (inactive)";
    }
    Ok(label)
}

/// get_gameobject payloads as `/path [comps] active|inactive`, one per line.
fn go_list(data: &Value, ctx: &Context) -> Result<String, UcliError> {
    let mut lines = Vec::new();
    for go in py_iter_or_empty(Some(data))? {
        lines.push(go_line(&go)?);
    }
    Ok(limit_lines(lines, ctx.limit).join("\n"))
}

fn go_line(go: &Value) -> Result<String, UcliError> {
    let path = match py_get(go, "path")?.filter(|p| p.truthy()) {
        Some(p) => py_str(p),
        None => py_get(go, "name")?.map(py_str).unwrap_or_else(|| "?".into()),
    };
    let mut parts = vec![format!("/{path}")];
    let components = interesting_components(py_get(go, "componentTypes")?)?;
    if !components.is_empty() {
        parts.push(format!("[{components}]"));
    }
    let active = match py_get(go, "activeInHierarchy")? {
        Some(v) => v.truthy(),
        None => py_get(go, "active")?.map(Value::truthy).unwrap_or(true),
    };
    parts.push(if active { "active".into() } else { "inactive".into() });
    Ok(parts.join(" "))
}

fn first_line(text: &Value) -> Result<String, UcliError> {
    let stripped = strip_of(text)?;
    Ok(py_splitlines(&stripped).first().map(|l| py_strip(l).to_string()).unwrap_or_default())
}

/// Console entries deduplicated by (type, message): `E message ×count  file:line` (first location).
fn console(data: &Value, ctx: &Context) -> Result<String, UcliError> {
    let mut groups: Vec<(String, String, String, usize)> = Vec::new();
    for entry in py_iter_or_empty(Some(data))? {
        let (tag, message, location) = match &entry {
            Value::Str(_) => ("L".to_string(), first_line(&entry)?, String::new()),
            _ => {
                let message = first_line(py_get(&entry, "message")?.unwrap_or(&Value::Str(String::new())))?;
                let location = match py_get(&entry, "file")?.filter(|f| f.truthy()) {
                    Some(file) => {
                        let line = py_get(&entry, "line")?.map(py_str).unwrap_or_else(|| "0".into());
                        format!("{}:{line}", py_str(file))
                    }
                    None => String::new(),
                };
                let kind = py_get(&entry, "type")?.map(py_str).unwrap_or_default().to_lowercase();
                let tag = match kind.as_str() {
                    "error" | "exception" | "assert" => "E",
                    "warning" => "W",
                    _ => "L",
                };
                (tag.to_string(), message, location)
            }
        };
        match groups.iter_mut().find(|g| g.0 == tag && g.1 == message) {
            Some(group) => group.3 += 1,
            None => groups.push((tag, message, location, 1)),
        }
    }
    let lines: Vec<String> = groups
        .into_iter()
        .map(|(tag, message, location, count)| {
            let mut text = format!("{tag} {message}");
            if count > 1 {
                text += &format!(" ×{count}");
            }
            if location.is_empty() {
                text
            } else {
                format!("{text}  {location}")
            }
        })
        .collect();
    Ok(limit_lines(lines, ctx.limit).join("\n"))
}

/// A compile error parsed out of a console entry: `file(line,col): error CSxxxx: text`.
#[derive(Clone, PartialEq)]
pub struct CompileError {
    pub file: String,
    pub line: String,
    pub code: String,
    pub text: String,
}

impl CompileError {
    pub fn to_value(&self) -> Value {
        let mut map = Map::new();
        map.insert("file".into(), Value::Str(self.file.clone()));
        map.insert("line".into(), crate::json::int_value(&self.line));
        map.insert("code".into(), Value::Str(self.code.clone()));
        map.insert("text".into(), Value::Str(self.text.clone()));
        Value::Dict(map)
    }
}

/// `^(?P<file>.+?)\((?P<line>\d+),\d+\): (?P<kind>error|warning) (?P<code>CS\d+): (?P<text>.*)$`
fn match_unity_message(line: &str) -> Option<(String, String, String, String, String)> {
    let chars: Vec<char> = line.chars().collect();
    if chars.contains(&'\n') {
        return None;
    }
    let digits = |from: usize| chars[from.min(chars.len())..].iter().take_while(|c| c.is_ascii_digit()).count();
    let text_of = |a: usize, b: usize| chars[a..b].iter().collect::<String>();
    for open in 1..chars.len() {
        if chars[open] != '(' {
            continue;
        }
        let mut i = open + 1;
        let line_digits = digits(i);
        if line_digits == 0 {
            continue;
        }
        let line_no = text_of(i, i + line_digits);
        i += line_digits;
        if chars.get(i) != Some(&',') {
            continue;
        }
        i += 1;
        let col = digits(i);
        if col == 0 {
            continue;
        }
        i += col;
        let rest: String = chars[i..].iter().collect();
        let Some(rest) = rest.strip_prefix("): ") else { continue };
        let (kind, rest) = if let Some(r) = rest.strip_prefix("error ") {
            ("error", r)
        } else if let Some(r) = rest.strip_prefix("warning ") {
            ("warning", r)
        } else {
            continue;
        };
        let Some(rest) = rest.strip_prefix("CS") else { continue };
        let code_digits = rest.chars().take_while(|c| c.is_ascii_digit()).count();
        if code_digits == 0 {
            continue;
        }
        let code = format!("CS{}", &rest[..code_digits]);
        let Some(text) = rest[code_digits..].strip_prefix(": ") else { continue };
        return Some((text_of(0, open), line_no, kind.to_string(), code, text.to_string()));
    }
    None
}

fn parse_compile_error(entry: &Value) -> Result<Option<CompileError>, UcliError> {
    let message = match entry {
        Value::Str(_) => entry.clone(),
        _ => py_get(entry, "message")?.cloned().unwrap_or_else(|| Value::Str(String::new())),
    };
    let Value::Str(message) = message else { return Err(no_attribute(&message, "splitlines")) };
    for line in py_splitlines(&message) {
        if let Some((file, line_no, kind, code, text)) = match_unity_message(py_strip(&line)) {
            if kind == "error" {
                let line_no = line_no.trim_start_matches('0');
                return Ok(Some(CompileError {
                    file: file.replace('\\', "/"),
                    line: if line_no.is_empty() { "0".into() } else { line_no.into() },
                    code,
                    text,
                }));
            }
        }
    }
    Ok(None)
}

/// Compile errors parsed out of console entries, first occurrence order, duplicates dropped.
pub fn unique_compile_errors(entries: &Value) -> Result<Vec<CompileError>, UcliError> {
    let mut errors: Vec<CompileError> = Vec::new();
    for entry in py_iter_or_empty(Some(entries))? {
        if let Some(parsed) = parse_compile_error(&entry)? {
            if !errors.contains(&parsed) {
                errors.push(parsed);
            }
        }
    }
    Ok(errors)
}

/// `compiled ok`, or `N errors` + up to 20 `file:line CSxxxx message` lines.
fn compile_errors(data: &Value) -> Result<String, UcliError> {
    let errors = unique_compile_errors(data)?;
    if errors.is_empty() {
        return Ok("compiled ok".into());
    }
    let noun = if errors.len() == 1 { "error" } else { "errors" };
    let mut lines = vec![format!("{} {noun}", errors.len())];
    for e in errors.iter().take(COMPILE_ERROR_LINES) {
        lines.push(format!("{}:{} {} {}", e.file, e.line, e.code, e.text));
    }
    if errors.len() > COMPILE_ERROR_LINES {
        lines.push(format!("… +{} more", errors.len() - COMPILE_ERROR_LINES));
    }
    Ok(lines.join("\n"))
}

/// `data.get(key) or default` for a value that must be a dict.
fn get_or<'a>(data: &'a Value, key: &str, default: &'a Value) -> Result<&'a Value, UcliError> {
    Ok(py_get(data, key)?.filter(|v| v.truthy()).unwrap_or(default))
}

/// `data.get(key, default)` (the default only when the key is missing).
fn get_default(data: &Value, key: &str, default: Value) -> Result<Value, UcliError> {
    Ok(py_get(data, key)?.cloned().unwrap_or(default))
}

/// A failed test.job with failing assertions: the tests ran, so exit 5 (formatters.is_failed_run).
pub fn is_failed_run(data: &Value) -> bool {
    data.get("status").and_then(Value::as_str) == Some("failed") && !data.get("error").map(Value::truthy).unwrap_or(false)
}

/// test.job payload -> `G: P pass / F fail / S skip (t s)` + one line per failing test.
fn test_summary(data: &Value) -> Result<String, UcliError> {
    let empty = Value::Dict(Map::new());
    if py_get(data, "status")?.and_then(Value::as_str) == Some("failed") {
        if let Some(error) = py_get(data, "error")?.filter(|e| e.truthy()) {
            let job = py_get(data, "job_id")?.map(py_str).unwrap_or_else(|| "?".into());
            return Ok(format!("error: test job {job} failed: {}", py_str(error)));
        }
        return summary_from_progress(data);
    }
    let result = get_or(data, "result", &empty)?;
    let summary = get_or(result, "summary", &empty)?;
    let leaves = py_iter_or_empty(py_get(result, "results")?)?;
    let mut inconclusive = 0;
    for test in &leaves {
        if state_of(test)? == "inconclusive" {
            inconclusive += 1;
        }
    }
    let count = |key: &str| -> Result<String, UcliError> { Ok(py_str(&get_default(summary, key, Value::Int(0))?)) };
    let duration = py_round1(&get_default(summary, "durationSeconds", Value::Int(0))?)?;
    let mut head = format!(
        "{}: {} pass / {} fail / {} skip",
        summary_label(data)?,
        count("passed")?,
        count("failed")?,
        count("skipped")?
    );
    if inconclusive > 0 {
        head += &format!(" / {inconclusive} inconclusive");
    }
    head += &format!(" ({}s)", fmt_scalar(&duration));
    let mut lines = vec![head];
    for test in &leaves {
        if is_failed(test)? {
            lines.push(failure_line(test)?);
        }
    }
    Ok(lines.join("\n"))
}

fn summary_from_progress(data: &Value) -> Result<String, UcliError> {
    let empty = Value::Dict(Map::new());
    let zero = Value::Int(0);
    let progress = get_or(data, "progress", &empty)?;
    let failures = py_iter_or_empty(py_get(progress, "failures_so_far")?)?;
    let completed = get_or(progress, "completed", &zero)?.clone();
    let capped = py_get(progress, "failures_capped")?.map(Value::truthy).unwrap_or(false);
    let counts = if capped {
        format!("{}+ fail / {} run", failures.len(), py_str(&completed))
    } else {
        let passed = py_sub(&completed, &Value::Int(failures.len() as i64))?;
        let passed = match passed {
            Value::Int(n) => Value::Int(n.max(0)),
            Value::Float(f) => {
                if f >= 0.0 {
                    Value::Float(f)
                } else {
                    Value::Int(0)
                }
            }
            other => other,
        };
        format!("{} pass / {} fail", py_str(&passed), failures.len())
    };
    let seconds = job_seconds(data)?;
    let duration = py_round1(&Value::Float(seconds))?;
    let mut lines = vec![format!("{}: {counts} ({}s)", summary_label(data)?, fmt_scalar(&duration))];
    for failure in &failures {
        lines.push(failure_line(failure)?);
    }
    Ok(lines.join("\n"))
}

fn job_seconds(data: &Value) -> Result<f64, UcliError> {
    let as_int = |v: Option<&Value>| match v {
        Some(Value::Int(i)) => Some(*i as f64),
        Some(Value::Bool(b)) => Some(f64::from(u8::from(*b))),
        _ => None,
    };
    match (as_int(py_get(data, "started_unix_ms")?), as_int(py_get(data, "finished_unix_ms")?)) {
        (Some(started), Some(finished)) => Ok((finished - started) / 1000.0),
        _ => Ok(0.0),
    }
}

fn summary_label(data: &Value) -> Result<String, UcliError> {
    for key in ["label", "mode"] {
        if let Some(v) = py_get(data, key)?.filter(|v| v.truthy()) {
            return Ok(py_str(v));
        }
    }
    Ok("tests".into())
}

fn state_of(test: &Value) -> Result<String, UcliError> {
    let state = py_get(test, "state")?.map(py_str).unwrap_or_default();
    let head = state.split(':').next().unwrap_or_default();
    Ok(py_strip(head).to_lowercase())
}

fn is_failed(test: &Value) -> Result<bool, UcliError> {
    Ok(!matches!(state_of(test)?.as_str(), "passed" | "skipped" | "inconclusive" | "ignored"))
}

fn failure_line(test: &Value) -> Result<String, UcliError> {
    let mut name = None;
    for key in ["fullName", "full_name"] {
        if let Some(v) = py_get(test, key)?.filter(|v| v.truthy()) {
            name = Some(py_str(v));
            break;
        }
    }
    let name = match name {
        Some(n) => n,
        None => py_get(test, "name")?.map(py_str).unwrap_or_else(|| "?".into()),
    };
    let message = py_get(test, "message")?.filter(|m| m.truthy()).cloned().unwrap_or(Value::Str(String::new()));
    let line = format!("FAIL {name}: {}", first_line(&message)?);
    Ok(line.trim_end_matches([':', ' ']).to_string())
}

// ---- reflect -----------------------------------------------------------------------------------------------

fn reflect_value(data: &Value) -> String {
    let value = match data {
        Value::Dict(map) => map.get("value").cloned().unwrap_or(Value::Null),
        other => other.clone(),
    };
    if value == Value::Str(String::new()) {
        "(empty)".into()
    } else {
        py_str(&value)
    }
}

fn reflect_find(data: &Value) -> Result<String, UcliError> {
    let mut items = py_iter_or_empty(py_get(data, "items")?)?;
    let total = match py_get(data, "total")? {
        None => Value::Int(items.len() as i64),
        Some(v) => int_of(v)?,
    };
    if let Value::Int(hidden) = py_sub(&total, &Value::Int(items.len() as i64))? {
        if hidden > 0 {
            items.push(Value::Str(format!("… +{hidden} more (--limit)")));
        }
    }
    if items.is_empty() {
        return Ok("no matches".into());
    }
    py_join("\n", &items)
}

/// `int(value)` of a decoded value.
pub fn int_of(value: &Value) -> Result<Value, UcliError> {
    match value {
        Value::Int(_) | Value::BigInt(_) => Ok(value.clone()),
        Value::Bool(b) => Ok(Value::Int(i64::from(*b))),
        Value::Float(f) if f.is_finite() => Ok(Value::Int(f.trunc() as i64)),
        Value::Float(f) if f.is_nan() => Err(crash("ValueError", "cannot convert float NaN to integer")),
        Value::Float(_) => Err(crash("OverflowError", "cannot convert float infinity to integer")),
        Value::Str(s) => crate::args::py_int(s).ok_or_else(|| {
            crash("ValueError", format!("invalid literal for int() with base 10: {}", crate::json::repr_str(s)))
        }),
        other => Err(crash(
            "TypeError",
            format!("int() argument must be a string, a bytes-like object or a real number, not '{}'", py_type_name(other)),
        )),
    }
}
