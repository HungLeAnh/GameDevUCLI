//! Optional per-project data: `<project root>/.ucli/config.toml` (ucli/projconfig.py): here-fields and aliases.

use crate::json::{repr_str, Map, Value};
use crate::util::{read_text, ReadError};
use std::path::Path;

#[derive(Default)]
pub struct ProjectConfig {
    pub here_fields: Map,
    pub aliases: Map,
}

/// A missing file is an empty config; an unreadable one prints one `warning:` line (stderr) and is empty.
pub fn load(root: Option<&Path>) -> ProjectConfig {
    let Some(root) = root else { return ProjectConfig::default() };
    let path = root.join(".ucli").join("config.toml");
    let reason = match read_text(&path, false) {
        Ok(text) => match crate::toml::loads(&text) {
            Ok(data) => return from_data(&data),
            Err(message) => message,
        },
        Err(ReadError::Io(e)) if e.kind() == std::io::ErrorKind::NotFound => return ProjectConfig::default(),
        Err(ReadError::Io(e)) => match e.raw_os_error() {
            Some(code) if !cfg!(windows) || code == 5 => {
                let errno = if code == 5 { 13 } else { code };
                format!("[Errno {errno}] {}: {}", crate::util::strerror(&e), repr_str(&crate::paths::py_path(&path)))
            }
            _ => crate::bridge::os_error_text(&e),
        },
        Err(ReadError::Decode(message)) => message,
    };
    let reason: Vec<&str> = reason.split_whitespace().collect();
    crate::eprint_line(&format!("warning: ignoring {}: {}", crate::paths::py_path(&path), reason.join(" ")));
    ProjectConfig::default()
}

fn from_data(data: &Map) -> ProjectConfig {
    let mut here_fields = Map::new();
    if let Some(Value::Dict(here)) = data.get("here") {
        for (k, v) in string_pairs(Some(&Value::Dict(here.clone()))).iter() {
            here_fields.insert(k.clone(), v.clone());
        }
        for (k, v) in string_pairs(here.get("fields")).iter() {
            here_fields.insert(k.clone(), v.clone());
        }
    }
    ProjectConfig { here_fields, aliases: string_pairs(data.get("aliases")) }
}

fn string_pairs(table: Option<&Value>) -> Map {
    let mut out = Map::new();
    if let Some(Value::Dict(map)) = table {
        for (k, v) in map.iter() {
            if let Value::Str(_) = v {
                out.insert(k.clone(), v.clone());
            }
        }
    }
    out
}
