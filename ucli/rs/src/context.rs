//! Exit codes, the per-invocation Context, a command Result and the two failure kinds (ucli/context.py, peer.py).

use crate::json::Value;
use std::path::PathBuf;

pub const EXIT_OK: i32 = 0;
pub const EXIT_FAILED: i32 = 1;
pub const EXIT_USAGE: i32 = 2;
pub const EXIT_UNREACHABLE: i32 = 3;
pub const EXIT_TIMEOUT: i32 = 4;
pub const EXIT_TESTS_FAILED: i32 = 5;
pub const EXIT_COMPILE_ERRORS: i32 = 6;

pub const DEFAULT_TIMEOUT_SECONDS: f64 = 60.0;
pub const ERROR_DETAIL_LINES: usize = 5;

/// An expected failure: printed as `error: <message>` (+ detail lines) and mapped to an exit code.
#[derive(Debug, Clone)]
pub struct UcliError {
    pub message: String,
    pub exit_code: i32,
    pub details: Vec<String>,
    /// The failing tool's payload, when there was one.
    pub data: Value,
    /// Which Python exception this stands for; script.run_line treats them differently.
    pub kind: ErrKind,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ErrKind {
    /// A UcliError.
    Ucli,
    /// A PeerError raised past the runner (the CLI converts it; run_line makes it exit 1).
    Peer,
    /// Any other exception: run_line does not catch it, the CLI prints `error: Type: message`.
    Crash,
}

impl UcliError {
    pub fn new(message: impl Into<String>, exit_code: i32) -> Self {
        UcliError { message: message.into(), exit_code, details: Vec::new(), data: Value::Null, kind: ErrKind::Ucli }
    }
}

/// What the Python CLI's last-resort handler prints for an exception it did not expect: `error: <Type>: <message>`,
/// exit 1. Used where a handler or formatter would raise on a reply of an unexpected shape.
pub fn crash(kind: &str, message: impl AsRef<str>) -> UcliError {
    UcliError { kind: ErrKind::Crash, ..UcliError::new(format!("{kind}: {}", message.as_ref()), EXIT_FAILED) }
}

pub fn usage_error(message: impl Into<String>) -> UcliError {
    UcliError::new(message, EXIT_USAGE)
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum PeerKind {
    Unreachable,
    Tool,
    Timeout,
    Protocol,
}

/// A peer call failed. `sent` = the request frame was fully written; `reused` = over a socket opened earlier.
#[derive(Debug, Clone)]
pub struct PeerError {
    pub kind: PeerKind,
    pub message: String,
    pub data: Value,
    pub sent: bool,
    pub reused: bool,
}

impl PeerError {
    pub fn new(kind: PeerKind, message: impl Into<String>) -> Self {
        PeerError { kind, message: message.into(), data: Value::Null, sent: false, reused: false }
    }
}

/// What a command can fail with: a UcliError, or a PeerError the CLI boundary converts (runner.to_ucli_error).
#[derive(Debug, Clone)]
pub enum Failure {
    Ucli(UcliError),
    Peer(PeerError),
}

impl From<UcliError> for Failure {
    fn from(e: UcliError) -> Self {
        Failure::Ucli(e)
    }
}

impl From<PeerError> for Failure {
    fn from(e: PeerError) -> Self {
        Failure::Peer(e)
    }
}

pub type Outcome<T> = Result<T, Failure>;

#[derive(Debug, Clone)]
pub struct Context {
    pub project_root: Option<PathBuf>,
    pub port: Option<i64>,
    pub device: bool,
    pub device_serial: Option<String>,
    pub json: bool,
    pub max_chars: Option<i64>,
    pub fields: Option<Vec<String>>,
    pub limit: Option<i64>,
    pub timeout: f64,
    pub timeout_explicit: bool,
    pub quiet: bool,
    pub verbose: bool,
}

impl Default for Context {
    fn default() -> Self {
        Context {
            project_root: None,
            port: None,
            device: false,
            device_serial: None,
            json: false,
            max_chars: None,
            fields: None,
            limit: None,
            timeout: DEFAULT_TIMEOUT_SECONDS,
            timeout_explicit: false,
            quiet: false,
            verbose: false,
        }
    }
}

#[derive(Debug, Clone)]
pub struct CmdResult {
    pub ok: bool,
    pub text: String,
    pub data: Value,
    pub exit_code: i32,
}

impl CmdResult {
    pub fn ok(text: impl Into<String>, data: Value) -> Self {
        CmdResult { ok: true, text: text.into(), data, exit_code: EXIT_OK }
    }
    pub fn new(ok: bool, text: impl Into<String>, data: Value, exit_code: i32) -> Self {
        CmdResult { ok, text: text.into(), data, exit_code }
    }
}
