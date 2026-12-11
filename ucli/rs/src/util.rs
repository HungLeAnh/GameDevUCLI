//! Small ports of Python library behaviour: strict base64 decoding (binascii.a2b_base64, strict_mode), the local
//! time stamp `shot` names files with, `tempfile.gettempdir()`, and text-mode file writes.

use std::path::{Path, PathBuf};

/// `base64.b64decode(text, validate=True)`; the error is binascii's message.
pub fn b64decode_strict(text: &str) -> Result<Vec<u8>, String> {
    if !text.is_ascii() {
        return Err("string argument should contain only ASCII characters".into());
    }
    let value = |c: u8| -> Option<u8> {
        match c {
            b'A'..=b'Z' => Some(c - b'A'),
            b'a'..=b'z' => Some(c - b'a' + 26),
            b'0'..=b'9' => Some(c - b'0' + 52),
            b'+' => Some(62),
            b'/' => Some(63),
            _ => None,
        }
    };
    let data = text.as_bytes();
    let mut out = Vec::with_capacity(data.len() / 4 * 3);
    let (mut quad_pos, mut left, mut pads) = (0u8, 0u8, 0u8);
    let mut padding_started = false;
    for (i, &c) in data.iter().enumerate() {
        if c == b'=' {
            padding_started = true;
            if quad_pos == 0 {
                return Err(if i == 0 { "Leading padding not allowed" } else { "Excess padding not allowed" }.into());
            }
            if quad_pos >= 2 && {
                pads += 1;
                quad_pos + pads >= 4
            } {
                if i + 1 < data.len() {
                    return Err("Excess data after padding".into());
                }
                return Ok(out);
            }
            continue;
        }
        let Some(v) = value(c) else { return Err("Only base64 data is allowed".into()) };
        if padding_started {
            return Err("Discontinuous padding not allowed".into());
        }
        pads = 0;
        match quad_pos {
            0 => {
                quad_pos = 1;
                left = v;
            }
            1 => {
                quad_pos = 2;
                out.push((left << 2) | (v >> 4));
                left = v & 0x0f;
            }
            2 => {
                quad_pos = 3;
                out.push((left << 4) | (v >> 2));
                left = v & 0x03;
            }
            _ => {
                quad_pos = 0;
                out.push((left << 6) | v);
                left = 0;
            }
        }
    }
    match quad_pos {
        0 => Ok(out),
        1 => Err(format!(
            "Invalid base64-encoded string: number of data characters ({}) cannot be 1 more than a multiple of 4",
            out.len() / 3 * 4 + 1
        )),
        _ => Err("Incorrect padding".into()),
    }
}

/// `datetime.now().strftime("%Y%m%d-%H%M%S")`
pub fn local_timestamp() -> String {
    let (y, mo, d, h, mi, s) = local_now();
    format!("{y:04}{mo:02}{d:02}-{h:02}{mi:02}{s:02}")
}

#[cfg(windows)]
fn local_now() -> (u16, u16, u16, u16, u16, u16) {
    #[repr(C)]
    struct SystemTime {
        year: u16,
        month: u16,
        day_of_week: u16,
        day: u16,
        hour: u16,
        minute: u16,
        second: u16,
        milliseconds: u16,
    }
    #[link(name = "kernel32")]
    extern "system" {
        fn GetLocalTime(time: *mut SystemTime);
    }
    let mut t = SystemTime { year: 0, month: 0, day_of_week: 0, day: 0, hour: 0, minute: 0, second: 0, milliseconds: 0 };
    unsafe { GetLocalTime(&mut t) };
    (t.year, t.month, t.day, t.hour, t.minute, t.second)
}

#[cfg(unix)]
fn local_now() -> (u16, u16, u16, u16, u16, u16) {
    #[repr(C)]
    struct Tm {
        sec: i32,
        min: i32,
        hour: i32,
        mday: i32,
        mon: i32,
        year: i32,
        wday: i32,
        yday: i32,
        isdst: i32,
        gmtoff: i64,
        zone: *const u8,
    }
    extern "C" {
        fn time(t: *mut i64) -> i64;
        fn localtime_r(t: *const i64, out: *mut Tm) -> *mut Tm;
    }
    let mut tm = Tm { sec: 0, min: 0, hour: 0, mday: 0, mon: 0, year: 0, wday: 0, yday: 0, isdst: 0, gmtoff: 0, zone: std::ptr::null() };
    unsafe {
        let now = time(std::ptr::null_mut());
        localtime_r(&now, &mut tm);
    }
    ((tm.year + 1900) as u16, (tm.mon + 1) as u16, tm.mday as u16, tm.hour as u16, tm.min as u16, tm.sec as u16)
}

/// `tempfile.gettempdir()`: TMPDIR, TEMP, TMP (the first one set to an existing folder), else the platform default.
pub fn temp_dir() -> PathBuf {
    for name in ["TMPDIR", "TEMP", "TMP"] {
        if let Some(dir) = std::env::var_os(name).filter(|v| !v.is_empty()) {
            let path = PathBuf::from(dir);
            if path.is_dir() {
                return absolute(&path);
            }
        }
    }
    absolute(&std::env::temp_dir())
}

/// `os.path.abspath`: absolute and normalized, links not followed.
pub fn absolute(path: &Path) -> PathBuf {
    let joined = if path.is_absolute() {
        path.to_path_buf()
    } else {
        std::env::current_dir().unwrap_or_default().join(path)
    };
    let mut out = PathBuf::new();
    for part in joined.components() {
        match part {
            std::path::Component::CurDir => {}
            std::path::Component::ParentDir => {
                out.pop();
            }
            other => out.push(other.as_os_str()),
        }
    }
    out
}

/// `Path.write_text(text, encoding="utf-8")`: text mode, so `\n` is written as `\r\n` on Windows.
pub fn write_text(path: &Path, text: &str) -> std::io::Result<()> {
    std::fs::write(path, text_mode(text))
}

pub fn text_mode(text: &str) -> String {
    if cfg!(windows) {
        text.replace('\n', "\r\n")
    } else {
        text.to_string()
    }
}

/// `Path.read_text(encoding=...)`: universal newlines (`\r\n` and `\r` become `\n`); `sig` drops a UTF-8 BOM.
pub fn read_text(path: &Path, sig: bool) -> Result<String, ReadError> {
    let bytes = std::fs::read(path).map_err(ReadError::Io)?;
    let bytes = if sig { bytes.strip_prefix(b"\xef\xbb\xbf").unwrap_or(&bytes).to_vec() } else { bytes };
    let text = String::from_utf8(bytes).map_err(|e| {
        let at = e.utf8_error().valid_up_to();
        ReadError::Decode(format!(
            "'utf-8' codec can't decode byte 0x{:02x} in position {at}: invalid start byte",
            e.as_bytes()[at]
        ))
    })?;
    Ok(text.replace("\r\n", "\n").replace('\r', "\n"))
}

pub enum ReadError {
    Io(std::io::Error),
    Decode(String),
}

/// `exc.strerror or exc` of a failed file operation, as Python names it.
pub fn strerror(error: &std::io::Error) -> String {
    match error.kind() {
        std::io::ErrorKind::NotFound => "No such file or directory".into(),
        std::io::ErrorKind::PermissionDenied => "Permission denied".into(),
        std::io::ErrorKind::AlreadyExists => "File exists".into(),
        _ if error.raw_os_error() == Some(5) => "Permission denied".into(),
        _ => crate::bridge::os_error_text(error),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn base64_errors_match_binascii() {
        assert_eq!(b64decode_strict("abc").unwrap_err(), "Incorrect padding");
        assert_eq!(b64decode_strict("ab=c").unwrap_err(), "Discontinuous padding not allowed");
        assert_eq!(b64decode_strict("=abc").unwrap_err(), "Leading padding not allowed");
        assert_eq!(b64decode_strict("abcd=").unwrap_err(), "Excess padding not allowed");
        assert_eq!(b64decode_strict("ab==ab==").unwrap_err(), "Excess data after padding");
        assert_eq!(b64decode_strict("abc!").unwrap_err(), "Only base64 data is allowed");
        assert!(b64decode_strict("abcde").unwrap_err().contains("(5)"));
        assert_eq!(b64decode_strict("aGk=").unwrap(), b"hi");
    }
}

// ---- processes -------------------------------------------------------------------------------------------

pub struct Completed {
    pub code: i32,
    pub stdout: Vec<u8>,
    pub stderr: Vec<u8>,
}

pub enum ProcessError {
    Timeout,
    Os(std::io::Error),
}

/// `subprocess.run(command, capture_output=..., timeout=...)` with stdin closed; output discarded when not captured.
pub fn run_process(command: &[String], timeout: Option<f64>, capture: bool) -> Result<Completed, ProcessError> {
    use std::process::{Command, Stdio};
    let mut child = Command::new(&command[0])
        .args(&command[1..])
        .stdin(Stdio::null())
        .stdout(if capture { Stdio::piped() } else { Stdio::null() })
        .stderr(if capture { Stdio::piped() } else { Stdio::null() })
        .spawn()
        .map_err(ProcessError::Os)?;
    let reader = |pipe: Option<Box<dyn std::io::Read + Send>>| {
        std::thread::spawn(move || {
            let mut buffer = Vec::new();
            if let Some(mut pipe) = pipe {
                let _ = pipe.read_to_end(&mut buffer);
            }
            buffer
        })
    };
    let out = reader(child.stdout.take().map(|p| Box::new(p) as Box<dyn std::io::Read + Send>));
    let err = reader(child.stderr.take().map(|p| Box::new(p) as Box<dyn std::io::Read + Send>));
    let deadline = timeout.map(|t| std::time::Instant::now() + std::time::Duration::from_secs_f64(t.max(0.0)));
    let status = loop {
        match child.try_wait().map_err(ProcessError::Os)? {
            Some(status) => break status,
            None => {
                if deadline.map_or(false, |d| std::time::Instant::now() >= d) {
                    let _ = child.kill();
                    let _ = child.wait();
                    return Err(ProcessError::Timeout);
                }
                std::thread::sleep(std::time::Duration::from_millis(5));
            }
        }
    };
    Ok(Completed { code: status.code().unwrap_or(1), stdout: out.join().unwrap_or_default(), stderr: err.join().unwrap_or_default() })
}

/// editors.start_detached: a process that outlives ucli (detached, its own process group on Windows).
pub fn start_detached(command: &[String]) -> std::io::Result<()> {
    use std::process::{Command, Stdio};
    let mut cmd = Command::new(&command[0]);
    cmd.args(&command[1..]).stdin(Stdio::null()).stdout(Stdio::null()).stderr(Stdio::null());
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        cmd.creation_flags(0x0000_0008 | 0x0000_0200);
    }
    cmd.spawn().map(|_| ())
}

/// `shutil.which(cmd)` (Python 3.12): on Windows the current folder first, then PATH, each name tried with the
/// PATHEXT extensions (and as given when it already ends with one). The result keeps the folder as written.
pub fn which(cmd: &str) -> Option<String> {
    let path = std::env::var("PATH").ok()?;
    if path.is_empty() {
        return None;
    }
    let separator = if cfg!(windows) { ';' } else { ':' };
    let mut dirs: Vec<String> = path.split(separator).map(str::to_string).collect();
    let mut files = vec![cmd.to_string()];
    if cfg!(windows) {
        if std::env::var_os("NoDefaultCurrentDirectoryInExePath").is_none() {
            dirs.insert(0, ".".into());
        }
        let pathext = std::env::var("PATHEXT").ok().filter(|v| !v.is_empty())
            .unwrap_or_else(|| ".COM;.EXE;.BAT;.CMD;.VBS;.JS;.WS;.MSC".into());
        let exts: Vec<String> = pathext.split(';').filter(|e| !e.is_empty()).map(|e| e.trim_end_matches('.').to_string()).collect();
        files = exts.iter().map(|e| format!("{cmd}{e}")).collect();
        if exts.iter().any(|e| cmd.to_uppercase().ends_with(&e.to_uppercase())) {
            files.insert(0, cmd.to_string());
        }
    }
    let mut seen: Vec<String> = Vec::new();
    for dir in dirs {
        let norm = if cfg!(windows) { dir.to_lowercase().replace('/', "\\") } else { dir.clone() };
        if seen.contains(&norm) {
            continue;
        }
        seen.push(norm);
        for file in &files {
            let name = join_like_python(&dir, file);
            let p = Path::new(&name);
            if p.exists() && !p.is_dir() {
                return Some(name);
            }
        }
    }
    None
}

/// `os.path.join(dir, name)`.
pub fn join_like_python(dir: &str, name: &str) -> String {
    if dir.is_empty() {
        return name.to_string();
    }
    let sep = if cfg!(windows) { '\\' } else { '/' };
    if dir.ends_with('/') || dir.ends_with('\\') || (cfg!(windows) && dir.len() == 2 && dir.ends_with(':')) {
        format!("{dir}{name}")
    } else {
        format!("{dir}{sep}{name}")
    }
}

/// `tempfile.mkdtemp(prefix=...)`: a new folder `<temp>/<prefix><8 random chars>`.
pub fn mkdtemp(prefix: &str) -> std::io::Result<PathBuf> {
    const CHARS: &[u8] = b"abcdefghijklmnopqrstuvwxyz0123456789_";
    let base = temp_dir();
    let mut seed = std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).map(|d| d.as_nanos()).unwrap_or(0) as u64
        ^ (std::process::id() as u64).rotate_left(32);
    for _ in 0..100 {
        let mut name = String::from(prefix);
        for _ in 0..8 {
            seed ^= seed << 13;
            seed ^= seed >> 7;
            seed ^= seed << 17;
            name.push(CHARS[(seed % CHARS.len() as u64) as usize] as char);
        }
        let path = base.join(name);
        match std::fs::create_dir(&path) {
            Ok(()) => return Ok(path),
            Err(e) if e.kind() == std::io::ErrorKind::AlreadyExists => continue,
            Err(e) => return Err(e),
        }
    }
    Err(std::io::Error::new(std::io::ErrorKind::AlreadyExists, "no usable temporary directory name found"))
}
