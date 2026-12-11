//! Persistent per-user state under ~/.ucli (UCLI_HOME): cursors and the like (ucli/state.py).

use crate::context::{crash, UcliError};
use crate::discovery::state_dir;
use crate::json::{self, Value};

/// The parsed `<name>.json`, or None when it is missing or not valid JSON (the caller's default applies).
pub fn load_json(name: &str) -> Option<Value> {
    let bytes = std::fs::read(state_dir().join(format!("{name}.json"))).ok()?;
    let text = std::str::from_utf8(&bytes).ok()?;
    json::loads(text).ok()
}

/// Atomic write: a reader never sees a half-written file.
pub fn save_json(name: &str, value: &Value) -> Result<(), UcliError> {
    let dir = state_dir();
    let path = dir.join(format!("{name}.json"));
    let temp = dir.join(format!("{name}.json.tmp"));
    let fail = |e: std::io::Error| crash("OSError", crate::bridge::os_error_text(&e));
    std::fs::create_dir_all(&dir).map_err(fail)?;
    std::fs::write(&temp, json::dumps(value, true)).map_err(fail)?;
    std::fs::rename(&temp, &path).map_err(fail)?;
    Ok(())
}
