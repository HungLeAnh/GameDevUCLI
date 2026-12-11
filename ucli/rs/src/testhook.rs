//! Test hook for the parity harness (tests/rs_harness.py): when UCLI_RS_TEST_PATCHED names a Python function a test
//! has replaced (`adb.run`, `editors.run_unity`, ...), the call goes to that fake over UCLI_RS_TEST_CALLBACK instead of
//! doing the real work. Never set outside the test suite.

use crate::context::{crash, ErrKind, UcliError};
use crate::json::{self, Value};
use std::io::{BufRead, BufReader, Write};
use std::net::TcpStream;

pub fn patched(name: &str) -> bool {
    std::env::var("UCLI_RS_TEST_PATCHED").map_or(false, |list| list.split(',').any(|n| n == name))
}

/// Call the test's fake for `name` with JSON `args`; its exception comes back as the error Python would raise.
pub fn call(name: &str, args: Vec<Value>) -> Result<Value, UcliError> {
    let address = std::env::var("UCLI_RS_TEST_CALLBACK").map_err(|_| crash("RuntimeError", "no test callback"))?;
    let mut request = json::Map::new();
    request.insert("fn".into(), Value::Str(name.into()));
    request.insert("args".into(), Value::List(args));
    let io_fail = |e: std::io::Error| crash("RuntimeError", format!("test callback failed: {e}"));
    let mut stream = TcpStream::connect(&address).map_err(io_fail)?;
    stream.write_all((json::dumps(&Value::Dict(request), true) + "\n").as_bytes()).map_err(io_fail)?;
    let mut line = String::new();
    BufReader::new(stream).read_line(&mut line).map_err(io_fail)?;
    let reply = json::loads(&line).map_err(|e| crash("RuntimeError", format!("test callback reply: {e}")))?;
    if let Some(ok) = reply.get("ok") {
        return Ok(ok.clone());
    }
    let raised = reply.get("raise").cloned().unwrap_or(Value::Null);
    let kind = raised.get("type").map(json::py_str).unwrap_or_default();
    let message = raised.get("message").map(json::py_str).unwrap_or_default();
    match raised.get("ucli") {
        Some(Value::Dict(info)) => {
            let exit_code = info.get("exit_code").and_then(Value::as_i64).unwrap_or(1) as i32;
            let details = match info.get("details") {
                Some(Value::List(items)) => items.iter().map(json::py_str).collect(),
                _ => Vec::new(),
            };
            Err(UcliError { message, exit_code, details, data: Value::Null, kind: ErrKind::Ucli })
        }
        _ => Err(crash(&kind, message)),
    }
}

/// A float tunable the harness passes for a patched module constant.
pub fn seconds(name: &str, default: f64) -> f64 {
    std::env::var(name).ok().and_then(|v| v.trim().parse::<f64>().ok()).unwrap_or(default)
}
