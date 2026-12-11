//! The command specs, exported from the Python registry into registry.json (tools/export_registry.py) and embedded.

use crate::context::{usage_error, UcliError};
use crate::json::{self, Map, Value};
use std::sync::OnceLock;

const REGISTRY_JSON: &str = include_str!("../registry.json");

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Kind {
    Pos,
    Opt,
    Flag,
}

#[derive(Debug, Clone)]
pub struct Arg {
    pub name: String,
    pub key: Option<String>,
    pub kind: Kind,
    pub type_: String,
    pub required: bool,
    pub default: Value,
    pub short: Option<String>,
    pub help: String,
}

impl Arg {
    pub fn dest(&self) -> String {
        self.name.replace('-', "_")
    }
    pub fn param_key(&self) -> &str {
        self.key.as_deref().filter(|k| !k.is_empty()).unwrap_or(&self.name)
    }
}

#[derive(Debug, Clone)]
pub struct Spec {
    pub group: String,
    pub name: Option<String>,
    pub route: String,
    pub native: bool,
    pub wire_type: String,
    pub has_handler: bool,
    /// `module.function` of the Python handler, e.g. `ucli.groups.scene.run_tree`.
    pub handler: Option<String>,
    pub args: Vec<Arg>,
    pub fixed: Map,
    pub fmt: String,
    pub help: String,
    pub passthrough: bool,
    pub raw_tail: bool,
    pub default_timeout: Option<f64>,
}

impl Spec {
    /// `group name`, or `group` for a top-level command.
    pub fn words(&self) -> String {
        match &self.name {
            Some(name) => format!("{} {}", self.group, name),
            None => self.group.clone(),
        }
    }
}

pub struct Registry {
    pub group_words: Vec<String>,
    pub specs: Vec<Spec>,
    /// Text the handlers send verbatim (export_registry._templates).
    pub templates: Map,
}

/// One exported template, e.g. `scenebulk_prelude`.
pub fn template(name: &str) -> &'static str {
    registry().templates.get(name).and_then(Value::as_str).unwrap_or_default()
}

pub fn registry() -> &'static Registry {
    static REGISTRY: OnceLock<Registry> = OnceLock::new();
    REGISTRY.get_or_init(|| load(REGISTRY_JSON))
}

fn load(text: &str) -> Registry {
    let root = json::loads(text).expect("embedded registry.json is valid JSON");
    let group_words = list(&root, "group_words").iter().map(|w| string(w)).collect();
    let specs = list(&root, "specs").iter().map(spec_from).collect();
    let templates = root.get("templates").and_then(Value::as_dict).cloned().unwrap_or_default();
    Registry { group_words, specs, templates }
}

fn list<'a>(value: &'a Value, key: &str) -> &'a [Value] {
    match value.get(key) {
        Some(Value::List(items)) => items,
        _ => &[],
    }
}

fn string(value: &Value) -> String {
    value.as_str().unwrap_or_default().to_string()
}

fn opt_string(value: Option<&Value>) -> Option<String> {
    value.and_then(|v| v.as_str()).map(str::to_string)
}

fn boolean(value: Option<&Value>) -> bool {
    value.map(Value::truthy).unwrap_or(false)
}

fn spec_from(value: &Value) -> Spec {
    let get = |key: &str| value.get(key);
    Spec {
        group: opt_string(get("group")).unwrap_or_default(),
        name: opt_string(get("name")),
        route: opt_string(get("route")).unwrap_or_default(),
        native: boolean(get("native")),
        wire_type: opt_string(get("wire_type")).unwrap_or_default(),
        has_handler: boolean(get("has_handler")),
        handler: opt_string(get("handler")),
        args: list(value, "args").iter().map(arg_from).collect(),
        fixed: get("fixed").and_then(Value::as_dict).cloned().unwrap_or_default(),
        fmt: opt_string(get("fmt")).unwrap_or_else(|| "auto".into()),
        help: opt_string(get("help")).unwrap_or_default(),
        passthrough: boolean(get("passthrough")),
        raw_tail: boolean(get("raw_tail")),
        default_timeout: get("default_timeout").and_then(Value::as_f64),
    }
}

fn arg_from(value: &Value) -> Arg {
    let get = |key: &str| value.get(key);
    let kind = match get("kind").and_then(Value::as_str) {
        Some("pos") => Kind::Pos,
        Some("flag") => Kind::Flag,
        _ => Kind::Opt,
    };
    Arg {
        name: opt_string(get("name")).unwrap_or_default(),
        key: opt_string(get("key")),
        kind,
        type_: opt_string(get("type")).unwrap_or_else(|| "str".into()),
        required: boolean(get("required")),
        default: get("default").cloned().unwrap_or(Value::Null),
        short: opt_string(get("short")),
        help: opt_string(get("help")).unwrap_or_default(),
    }
}

pub fn find(group: &str, name: Option<&str>) -> Option<&'static Spec> {
    registry().specs.iter().find(|s| s.group == group && s.name.as_deref() == name)
}

/// Group words in registration order (the order `ucli help` lists them).
pub fn groups() -> Vec<&'static str> {
    let mut seen: Vec<&'static str> = Vec::new();
    for spec in &registry().specs {
        if !seen.contains(&spec.group.as_str()) {
            seen.push(&spec.group);
        }
    }
    seen
}

/// A group's specs, the bare top-level command first, then by action name.
pub fn specs_of(group: &str) -> Vec<&'static Spec> {
    let mut specs: Vec<&'static Spec> = registry().specs.iter().filter(|s| s.group == group).collect();
    specs.sort_by(|a, b| a.name.as_deref().unwrap_or("").cmp(b.name.as_deref().unwrap_or("")));
    specs
}

pub fn is_group_word(word: &str) -> bool {
    registry().group_words.iter().any(|w| w == word)
}

/// Pick the spec for `group [action] ...`; returns it with the remaining arguments.
pub fn resolve(argv: &[String]) -> Result<(&'static Spec, Vec<String>), UcliError> {
    let Some(word) = argv.first() else {
        return Err(usage_error("no command given (see: ucli help)"));
    };
    if argv.len() > 1 {
        if let Some(spec) = find(word, Some(&argv[1])) {
            return Ok((spec, argv[2..].to_vec()));
        }
    }
    if let Some(spec) = find(word, None) {
        return Ok((spec, argv[1..].to_vec()));
    }
    if !specs_of(word).is_empty() {
        let action = argv.get(1).map(String::as_str).unwrap_or("");
        return Err(usage_error(format!("unknown action '{word} {action}' (see: ucli help {word})")));
    }
    Err(usage_error(format!("unknown command '{word}' (see: ucli help)")))
}

pub fn usage_line(spec: &Spec) -> String {
    let mut words = vec![spec.group.clone()];
    if let Some(name) = &spec.name {
        words.push(name.clone());
    }
    for arg in &spec.args {
        if arg.kind == Kind::Pos {
            words.push(if arg.required { format!("<{}>", arg.name) } else { format!("[{}]", arg.name) });
        } else {
            let option = format!("--{}{}", arg.name, if arg.kind == Kind::Opt { " X" } else { "" });
            words.push(if arg.required { option } else { format!("[{option}]") });
        }
    }
    words.join(" ")
}
