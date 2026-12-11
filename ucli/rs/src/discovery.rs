//! The Editor's bridge discovery file `<state dir>/bridge-<project hash>.json` and its `.disabled` marker
//! (ucli/discovery.py, ucli/state.py).

use crate::json::{self, Value};
use std::path::{Path, PathBuf};
use std::time::SystemTime;

#[derive(Debug, Clone)]
#[allow(dead_code)] // pid: kept for parity with discovery.BridgeDiscovery
pub struct BridgeDiscovery {
    pub port: i64,
    pub pid: i64,
    pub token: String,
    pub reloading: bool,
    pub unity_version: String,
    /// Epoch seconds the reload was marked; None when not reloading.
    pub reloading_since: Option<f64>,
}

/// `~/.ucli`, or `UCLI_HOME` when set.
pub fn state_dir() -> PathBuf {
    match std::env::var_os("UCLI_HOME") {
        Some(dir) if !dir.is_empty() => PathBuf::from(dir),
        _ => home_dir().join(".ucli"),
    }
}

/// `Path.home()`: USERPROFILE (else HOMEDRIVE+HOMEPATH) on Windows, HOME elsewhere.
pub fn home_dir() -> PathBuf {
    if cfg!(windows) {
        if let Some(profile) = std::env::var_os("USERPROFILE").filter(|v| !v.is_empty()) {
            return PathBuf::from(profile);
        }
        let drive = std::env::var("HOMEDRIVE").unwrap_or_default();
        let path = std::env::var("HOMEPATH").unwrap_or_default();
        PathBuf::from(format!("{drive}{path}"))
    } else {
        PathBuf::from(std::env::var_os("HOME").unwrap_or_default())
    }
}

pub fn discovery_path(hash: &str) -> PathBuf {
    state_dir().join(format!("bridge-{hash}.json"))
}

pub fn disabled_marker_path(hash: &str) -> PathBuf {
    state_dir().join(format!("bridge-{hash}.disabled"))
}

/// None when the file is missing or malformed, or names a dead Editor (that file is deleted).
pub fn read_discovery(hash: &str) -> Option<BridgeDiscovery> {
    let path = discovery_path(hash);
    let payload = read_object(&path)?;
    let port = payload.get("port").filter(|v| v.is_int()).and_then(Value::as_i64)?;
    let pid = payload.get("pid").filter(|v| v.is_int()).and_then(Value::as_i64)?;
    let token = payload.get("token").and_then(Value::as_str).filter(|t| !t.is_empty())?.to_string();
    if !(0 < port && port < 65536) {
        return None;
    }
    if !pid_alive(pid) {
        let _ = std::fs::remove_file(&path);
        return None;
    }
    warn_if_others_can_read(&path);
    let reloading = payload.get("reloading").map(Value::truthy).unwrap_or(false);
    Some(BridgeDiscovery {
        port,
        pid,
        token,
        reloading,
        unity_version: payload.get("unity_version").filter(|v| v.truthy()).map(json::py_str).unwrap_or_default(),
        reloading_since: if reloading { modified_at(&path) } else { None },
    })
}

/// The pid a discovery file names, alive or not; None without a usable file.
pub fn recorded_pid(hash: &str) -> Option<i64> {
    read_object(&discovery_path(hash))?.get("pid").filter(|v| v.is_int()).and_then(Value::as_i64)
}

/// The pid of the live Editor that has this project's bridge turned off (a dead Editor's marker is deleted).
pub fn disabled_by(hash: &str) -> Option<i64> {
    let pid = read_object(&disabled_marker_path(hash))?.get("pid").filter(|v| v.is_int()).and_then(Value::as_i64)?;
    is_disabled(hash).then_some(pid)
}

/// True when a live Editor of this project has its bridge turned off; a dead Editor's marker is deleted.
pub fn is_disabled(hash: &str) -> bool {
    let path = disabled_marker_path(hash);
    let Some(payload) = read_object(&path) else { return false };
    let Some(pid) = payload.get("pid").filter(|v| v.is_int()).and_then(Value::as_i64) else { return false };
    if pid_alive(pid) {
        return true;
    }
    let _ = std::fs::remove_file(&path);
    false
}

fn read_object(path: &Path) -> Option<Value> {
    let bytes = std::fs::read(path).ok()?;
    let bytes = bytes.strip_prefix(b"\xef\xbb\xbf").unwrap_or(&bytes);
    let text = std::str::from_utf8(bytes).ok()?;
    match json::loads(text).ok()? {
        value @ Value::Dict(_) => Some(value),
        _ => None,
    }
}

fn modified_at(path: &Path) -> Option<f64> {
    let modified = std::fs::metadata(path).ok()?.modified().ok()?;
    let since = modified.duration_since(SystemTime::UNIX_EPOCH).ok()?;
    Some(since.as_secs_f64())
}

#[cfg(unix)]
fn warn_if_others_can_read(path: &Path) {
    use std::os::unix::fs::PermissionsExt;
    use std::sync::Mutex;
    static WARNED: Mutex<Vec<PathBuf>> = Mutex::new(Vec::new());
    let mut warned = WARNED.lock().unwrap();
    if warned.iter().any(|p| p == path) {
        return;
    }
    let Ok(meta) = std::fs::metadata(path) else { return };
    let mode = meta.permissions().mode();
    if mode & 0o044 == 0 {
        return;
    }
    warned.push(path.to_path_buf());
    eprintln!(
        "warning: {} is readable by other users (mode {:o}); whoever reads its token can drive this Editor. \
         Fix it with: chmod 600 {}",
        path.display(),
        mode & 0o777,
        path.display()
    );
}

#[cfg(not(unix))]
fn warn_if_others_can_read(_path: &Path) {}

/// Whether a process with this pid is running (never a signal on Windows).
pub fn pid_alive(pid: i64) -> bool {
    if pid <= 0 {
        return false;
    }
    platform_pid_alive(pid)
}

#[cfg(windows)]
fn platform_pid_alive(pid: i64) -> bool {
    use std::ffi::c_void;
    #[link(name = "kernel32")]
    extern "system" {
        fn OpenProcess(access: u32, inherit: i32, pid: u32) -> *mut c_void;
        fn GetExitCodeProcess(handle: *mut c_void, code: *mut u32) -> i32;
        fn CloseHandle(handle: *mut c_void) -> i32;
        fn GetLastError() -> u32;
    }
    const PROCESS_QUERY_LIMITED_INFORMATION: u32 = 0x1000;
    const ERROR_ACCESS_DENIED: u32 = 5;
    const STILL_ACTIVE: u32 = 259;
    let Ok(pid) = u32::try_from(pid) else { return false };
    unsafe {
        let handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
        if handle.is_null() {
            return GetLastError() == ERROR_ACCESS_DENIED;
        }
        let mut code: u32 = 0;
        let alive = if GetExitCodeProcess(handle, &mut code) == 0 { true } else { code == STILL_ACTIVE };
        CloseHandle(handle);
        alive
    }
}

#[cfg(unix)]
fn platform_pid_alive(pid: i64) -> bool {
    extern "C" {
        fn kill(pid: i32, sig: i32) -> i32;
    }
    let Ok(pid) = i32::try_from(pid) else { return false };
    if unsafe { kill(pid, 0) } == 0 {
        return true;
    }
    // ESRCH: no such process; EPERM: it exists, owned by someone else
    std::io::Error::last_os_error().raw_os_error() != Some(3)
}
