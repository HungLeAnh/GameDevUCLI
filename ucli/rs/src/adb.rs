//! adb, wrapped (ucli/adb.py), the `dev` group (groups/dev.py), and the device target of agent commands
//! (agent._connect_device_agent). Each step follows the Python; the parity harness can route `adb.run`,
//! `adb.devices` and `adb.find_adb` to a test's fakes (testhook).

use crate::context::{crash, usage_error, CmdResult, Context, UcliError, EXIT_FAILED, EXIT_TIMEOUT, EXIT_UNREACHABLE, EXIT_USAGE};
use crate::json::{self, fmt_g, py_str, Map, Value};
use crate::paths::py_path;
use crate::testhook;
use crate::util;
use std::path::{Path, PathBuf};

const ADB_TIMEOUT_SECONDS: f64 = 30.0;
pub const DEVICE_AGENT_PORT: i64 = 7777;
const NO_DEVICE_AGENT_MESSAGE: &str = "no ucli agent on device (build with UCLI_AGENT define)";
const NO_DEVICE_TOKEN_MESSAGE: &str = "no agent token on the device: `run-as <package> cat files/ucli-agent.json` failed (it \
needs a Development Build of the running game) and the game logged no UCLI-AGENT line; find the token by hand with: ucli dev \
log --grep UCLI-AGENT";

pub fn device_local_port() -> i64 {
    std::env::var("UCLI_RS_DEVICE_LOCAL_PORT").ok().and_then(|v| v.trim().parse().ok()).unwrap_or(17777)
}

pub struct Completed {
    pub code: i64,
    pub stdout: Vec<u8>,
    pub stderr: Vec<u8>,
}

#[derive(Clone)]
pub struct Device {
    pub serial: String,
    pub state: String,
    pub details: String,
}

impl Device {
    fn is_ready(&self) -> bool {
        self.state == "device"
    }
}

pub fn describe(device: &Device) -> String {
    [device.serial.as_str(), device.state.as_str(), device.details.as_str()]
        .iter()
        .filter(|p| !p.is_empty())
        .cloned()
        .collect::<Vec<_>>()
        .join(" ")
}

fn adb_filename() -> &'static str {
    if cfg!(windows) {
        "adb.exe"
    } else {
        "adb"
    }
}

/// `shutil.which(name)`, or the test's fake of it.
pub fn which(name: &str) -> Result<Option<String>, UcliError> {
    if testhook::patched("shutil.which") {
        return Ok(testhook::call("shutil.which", vec![Value::Str(name.into())])?.as_str().map(str::to_string));
    }
    Ok(util::which(name))
}

/// PATH, then ANDROID_HOME / ANDROID_SDK_ROOT, then the Android module of the project's Unity Editor.
pub fn find_adb(project_root: Option<&Path>) -> Result<PathBuf, UcliError> {
    if testhook::patched("adb.find_adb") {
        let root = project_root.map(|r| Value::Str(r.to_string_lossy().into_owned())).unwrap_or(Value::Null);
        return Ok(PathBuf::from(py_str(&testhook::call("adb.find_adb", vec![root])?)));
    }
    let mut candidates: Vec<PathBuf> = Vec::new();
    if let Some(found) = which("adb")? {
        candidates.push(PathBuf::from(found));
    }
    for name in ["ANDROID_HOME", "ANDROID_SDK_ROOT"] {
        if let Some(sdk) = std::env::var_os(name).filter(|v| !v.is_empty()) {
            candidates.push(PathBuf::from(sdk).join("platform-tools").join(adb_filename()));
        }
    }
    if let Some(root) = project_root {
        if let Some(editor) = crate::offline::project_editor(root)? {
            candidates.push(editor.join("Data/PlaybackEngines/AndroidPlayer/SDK/platform-tools").join(adb_filename()));
        }
    }
    candidates.into_iter().find(|c| c.is_file()).ok_or_else(|| {
        UcliError::new(
            "adb not found (put it on PATH, set ANDROID_HOME, or install the Editor's Android module)",
            EXIT_UNREACHABLE,
        )
    })
}

/// The adb session of this run: the project whose Editor may hold the adb to use.
pub struct Adb {
    pub hint: Option<PathBuf>,
}

impl Adb {
    /// `adb [-s serial] args`; the only place a process is started.
    pub fn run(&self, args: &[String], serial: Option<&str>, timeout: f64) -> Result<Completed, UcliError> {
        if testhook::patched("adb.run") {
            let list = Value::List(args.iter().cloned().map(Value::Str).collect());
            let serial = serial.map(|s| Value::Str(s.into())).unwrap_or(Value::Null);
            let reply = testhook::call("adb.run", vec![list, serial, Value::Float(timeout)])?;
            let raw = |key: &str| reply.get(key).and_then(Value::as_str).and_then(|t| util::b64decode_strict(t).ok()).unwrap_or_default();
            return Ok(Completed {
                code: reply.get("returncode").and_then(Value::as_i64).unwrap_or(0),
                stdout: raw("stdout"),
                stderr: raw("stderr"),
            });
        }
        let mut command = vec![py_path(&find_adb(self.hint.as_deref())?)];
        if let Some(serial) = serial {
            command.push("-s".into());
            command.push(serial.into());
        }
        command.extend(args.iter().cloned());
        match util::run_process(&command, Some(timeout), true) {
            Ok(done) => Ok(Completed { code: done.code as i64, stdout: done.stdout, stderr: done.stderr }),
            Err(util::ProcessError::Timeout) => {
                Err(UcliError::new(format!("adb {} timed out after {}s", args[0], fmt_g(timeout)), EXIT_TIMEOUT))
            }
            Err(util::ProcessError::Os(e)) => {
                Err(UcliError::new(format!("cannot run adb: {}", crate::bridge::os_error_text(&e)), EXIT_UNREACHABLE))
            }
        }
    }

    fn run_checked(&self, args: &[String], serial: Option<&str>, timeout: f64) -> Result<Vec<u8>, UcliError> {
        let process = self.run(args, serial, timeout)?;
        if process.code != 0 {
            let err = decode(&process.stderr);
            let text = if json::py_strip(&err).is_empty() { decode(&process.stdout) } else { err };
            let lines = json::py_splitlines(json::py_strip(&text));
            let first = lines.first().cloned().unwrap_or_else(|| format!("exit {}", process.code));
            return Err(UcliError::new(format!("adb {} failed: {first}", args[0]), EXIT_FAILED));
        }
        Ok(process.stdout)
    }

    fn run_text(&self, args: &[String], serial: Option<&str>, timeout: f64) -> Result<String, UcliError> {
        Ok(decode(&self.run_checked(args, serial, timeout)?))
    }

    pub fn devices(&self) -> Result<Vec<Device>, UcliError> {
        if testhook::patched("adb.devices") {
            let reply = testhook::call("adb.devices", vec![])?;
            let items = match reply {
                Value::List(items) => items,
                _ => Vec::new(),
            };
            return Ok(items
                .iter()
                .map(|d| {
                    let field = |i: usize| match d {
                        Value::List(parts) => parts.get(i).map(py_str).unwrap_or_default(),
                        _ => String::new(),
                    };
                    Device { serial: field(0), state: field(1), details: field(2) }
                })
                .collect());
        }
        Ok(parse_devices(&self.run_text(&strings(&["devices", "-l"]), None, ADB_TIMEOUT_SECONDS)?))
    }

    /// The device this invocation talks to (`-d [SERIAL]`).
    pub fn resolve_serial(&mut self, ctx: &Context) -> Result<String, UcliError> {
        self.hint = ctx.project_root.clone();
        let available = self.devices()?;
        select_serial(ctx.device_serial.as_deref().filter(|s| !s.is_empty()), &available)
    }

    /// `adb forward tcp:local tcp:remote` for this serial, unless `adb forward --list` already has it.
    fn ensure_forward(&self, serial: &str, local: i64, remote: i64) -> Result<(), UcliError> {
        let wanted = [serial.to_string(), format!("tcp:{local}"), format!("tcp:{remote}")];
        let listing = self.run_text(&strings(&["forward", "--list"]), None, ADB_TIMEOUT_SECONDS)?;
        if json::py_splitlines(&listing).iter().any(|line| line.split_whitespace().collect::<Vec<_>>() == wanted) {
            return Ok(());
        }
        self.run_text(&[String::from("forward"), wanted[1].clone(), wanted[2].clone()], Some(serial), ADB_TIMEOUT_SECONDS)?;
        Ok(())
    }

    /// The running dev build's agent token: its `ucli-agent.json` through `run-as`, else the last UCLI-AGENT log line
    /// (of the game's own pid when the package is known).
    fn fetch_agent_token(&self, serial: &str, package: Option<&str>) -> Result<Option<String>, UcliError> {
        let java = crate::regex::compile(r"[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+").unwrap();
        if let Some(package) = package.filter(|p| java.captures(p, true).and_then(|c| c[0].clone()).as_deref() == Some(p)) {
            let process = self.run(&strings(&["shell", "run-as", package, "cat", "files/ucli-agent.json"]), Some(serial), ADB_TIMEOUT_SECONDS)?;
            if let Some(token) = token_in_agent_file(&process) {
                return Ok(Some(token));
            }
            return self.token_in_game_log(serial, package);
        }
        let process = self.run(&strings(&["logcat", "-d", "-s", "Unity"]), Some(serial), ADB_TIMEOUT_SECONDS)?;
        if process.code != 0 {
            return Ok(None);
        }
        let pattern = crate::regex::compile(r"UCLI-AGENT token=([0-9a-f]{32}) port=\d+").unwrap();
        Ok(pattern.findall_group1(&decode(&process.stdout)).pop())
    }

    fn token_in_game_log(&self, serial: &str, package: &str) -> Result<Option<String>, UcliError> {
        let pidof = self.run(&strings(&["shell", "pidof", package]), Some(serial), ADB_TIMEOUT_SECONDS)?;
        let pids: Vec<String> =
            if pidof.code == 0 { decode(&pidof.stdout).split_whitespace().map(str::to_string).collect() } else { Vec::new() };
        if pids.is_empty() {
            return Ok(None);
        }
        let process = self.run(&strings(&["logcat", "-d", "-v", "brief", "-s", "Unity"]), Some(serial), ADB_TIMEOUT_SECONDS)?;
        if process.code != 0 {
            return Ok(None);
        }
        let brief = crate::regex::compile(r"^[VDIWEF]/\S+\s*\(\s*(\d+)\):.*?UCLI-AGENT token=([0-9a-f]{32}) port=\d+").unwrap();
        let mut last = None;
        for line in json::py_splitlines(&decode(&process.stdout)) {
            if let Some(caps) = brief.captures(&line, true) {
                if caps[1].as_ref().map_or(false, |pid| pids.contains(pid)) {
                    last = caps[2].clone();
                }
            }
        }
        Ok(last)
    }

    /// Log lines of `tags` in threadtime format: those stamped after `since`, or the last 500 without a cursor.
    fn logcat(&self, serial: &str, since: Option<&str>, tags: &[&str]) -> Result<Vec<String>, UcliError> {
        let mut args = strings(&["logcat", "-d", "-v", "threadtime"]);
        match since {
            Some(since) => args.extend([String::from("-T"), since.to_string()]),
            None => args.extend([String::from("-t"), String::from("500")]),
        }
        args.extend(tags.iter().map(|t| format!("{t}:V")));
        args.push("*:S".into());
        let output = self.run_text(&args, Some(serial), ADB_TIMEOUT_SECONDS)?;
        let lines: Vec<String> = json::py_splitlines(&output)
            .into_iter()
            .filter(|l| !l.is_empty() && !l.starts_with("--------- beginning of"))
            .collect();
        Ok(match since {
            Some(since) => lines.into_iter().filter(|l| line_timestamp(l).as_deref() != Some(since)).collect(),
            None => lines,
        })
    }
}

fn strings(items: &[&str]) -> Vec<String> {
    items.iter().map(|s| s.to_string()).collect()
}

pub fn decode(data: &[u8]) -> String {
    String::from_utf8_lossy(data).into_owned()
}

fn token_in_agent_file(process: &Completed) -> Option<String> {
    if process.code != 0 {
        return None;
    }
    let payload = json::loads(&decode(&process.stdout)).ok()?;
    let token = payload.get("token")?.as_str()?;
    (token.len() == 32 && token.chars().all(|c| c.is_ascii_digit() || ('a'..='f').contains(&c))).then(|| token.to_string())
}

/// `^\d\d-\d\d \d\d:\d\d:\d\d\.\d{3}` of a threadtime line.
pub fn line_timestamp(line: &str) -> Option<String> {
    let head: Vec<char> = line.chars().take(18).collect();
    let shape = "dd-dd dd:dd:dd.ddd";
    if head.len() < 18 {
        return None;
    }
    for (c, s) in head.iter().zip(shape.chars()) {
        let ok = if s == 'd' { c.is_ascii_digit() } else { *c == s };
        if !ok {
            return None;
        }
    }
    Some(head.into_iter().collect())
}

/// `adb devices -l` lines: `<serial> <state> key:value ...`; the header and daemon notices are skipped.
pub fn parse_devices(output: &str) -> Vec<Device> {
    let mut found = Vec::new();
    for line in json::py_splitlines(output) {
        let words: Vec<&str> = line.split_whitespace().collect();
        if words.len() < 2 || line.starts_with("List of devices") || line.starts_with("* ") {
            continue;
        }
        found.push(Device { serial: words[0].into(), state: words[1].into(), details: words[2..].join(" ") });
    }
    found
}

fn select_serial(requested: Option<&str>, available: &[Device]) -> Result<String, UcliError> {
    let described = || available.iter().map(describe).collect::<Vec<_>>();
    if let Some(requested) = requested {
        for device in available {
            if device.serial == requested {
                if !device.is_ready() {
                    return Err(UcliError::new(format!("device {requested} is {}", device.state), EXIT_UNREACHABLE));
                }
                return Ok(requested.to_string());
            }
        }
        let mut error =
            UcliError::new(format!("device {requested} is not connected (see: ucli dev devices)"), EXIT_UNREACHABLE);
        error.details = described();
        return Err(error);
    }
    let ready: Vec<&Device> = available.iter().filter(|d| d.is_ready()).collect();
    if ready.is_empty() {
        let mut error = UcliError::new("no device connected (see: ucli dev devices)", EXIT_UNREACHABLE);
        error.details = described();
        return Err(error);
    }
    if ready.len() > 1 {
        let mut error = UcliError::new("several devices connected; choose one with -d SERIAL", EXIT_USAGE);
        error.details = ready.iter().map(|d| describe(d)).collect();
        return Err(error);
    }
    Ok(ready[0].serial.clone())
}

/// Android `applicationIdentifier` from ProjectSettings/ProjectSettings.asset (project.android_package).
pub fn android_package(root: &Path) -> Option<String> {
    let text = util::read_text(&root.join("ProjectSettings").join("ProjectSettings.asset"), true).ok()?;
    let lines = json::py_splitlines(&text);
    let mut iter = lines.iter();
    while let Some(line) = iter.next() {
        if json::py_strip(line) == "applicationIdentifier:" {
            for entry in iter.by_ref() {
                // ^\s{4}(\w+):\s*(\S+)\s*$
                let chars: Vec<char> = entry.chars().collect();
                if chars.len() < 4 || !chars[..4].iter().all(|c| json::py_isspace(*c)) {
                    return None;
                }
                let rest: String = chars[4..].iter().collect();
                let name: String = rest.chars().take_while(|c| c.is_alphanumeric() || *c == '_').collect();
                let Some(after) = rest[name.len()..].strip_prefix(':') else { return None };
                if name.is_empty() {
                    return None;
                }
                let value = json::py_strip(after);
                if value.is_empty() || value.chars().any(json::py_isspace) {
                    return None;
                }
                if name == "Android" {
                    return Some(value.to_string());
                }
            }
            return None;
        }
    }
    None
}

/// The client of the device's agent, through `adb forward` (agent._connect_device_agent).
pub fn connect_device_agent(ctx: &Context, adb: &mut Adb) -> Result<crate::bridge::BridgeClient, UcliError> {
    let serial = adb.resolve_serial(ctx)?;
    let local = device_local_port();
    adb.ensure_forward(&serial, local, DEVICE_AGENT_PORT)?;
    let mut client = crate::bridge::BridgeClient::agent(local, ctx.timeout, None);
    if !client.ping() {
        client.close();
        return Err(UcliError::new(NO_DEVICE_AGENT_MESSAGE, EXIT_UNREACHABLE));
    }
    client.close();
    let package = ctx.project_root.as_deref().and_then(android_package);
    client.token = adb.fetch_agent_token(&serial, package.as_deref())?;
    if client.token.is_none() {
        return Err(UcliError::new(NO_DEVICE_TOKEN_MESSAGE, EXIT_UNREACHABLE));
    }
    Ok(client)
}

// ---- dev handlers ------------------------------------------------------------------------------------------

type Handled = Result<CmdResult, UcliError>;

pub fn run(adb: &mut Adb, session: &mut crate::runner::Session, ctx: &Context, handler: &str, params: &Map) -> Option<Handled> {
    Some(match handler {
        "run_devices" => run_devices(adb, ctx),
        "run_install" => run_install(adb, ctx, params),
        "run_launch" => run_launch(adb, ctx, params),
        "run_stop" => run_stop(adb, ctx, params),
        "run_log" => run_log(adb, ctx, params),
        "run_forward" => run_forward(adb, ctx),
        "run_dev_shot" => run_shot(adb, ctx),
        "run_shell" => run_shell(adb, ctx, params),
        "run_agent_define" => run_agent_define(session, ctx, params),
        _ => return None,
    })
}

fn run_devices(adb: &mut Adb, ctx: &Context) -> Handled {
    adb.hint = ctx.project_root.clone();
    let found = adb.devices()?;
    let text = found.iter().map(describe).collect::<Vec<_>>().join("\n");
    let data = found
        .iter()
        .map(|d| {
            let mut m = Map::new();
            m.insert("serial".into(), Value::Str(d.serial.clone()));
            m.insert("state".into(), Value::Str(d.state.clone()));
            m.insert("details".into(), Value::Str(d.details.clone()));
            Value::Dict(m)
        })
        .collect();
    Ok(CmdResult::ok(if text.is_empty() { "no devices".into() } else { text }, Value::List(data)))
}

fn run_forward(adb: &mut Adb, ctx: &Context) -> Handled {
    let serial = adb.resolve_serial(ctx)?;
    let local = device_local_port();
    adb.ensure_forward(&serial, local, DEVICE_AGENT_PORT)?;
    Ok(CmdResult::ok(format!("{serial}: tcp:{local} -> tcp:{DEVICE_AGENT_PORT}"), Value::Null))
}

fn run_install(adb: &mut Adb, ctx: &Context, params: &Map) -> Handled {
    let serial = adb.resolve_serial(ctx)?;
    let apk = params.get("apk").map(py_str).unwrap_or_default();
    let mut command = vec![String::from("install")];
    if params.get("replace").map(Value::truthy).unwrap_or(false) {
        command.push("-r".into());
    }
    command.push(apk.clone());
    adb.run_text(&command, Some(&serial), ctx.timeout.max(300.0))?;
    Ok(CmdResult::ok(format!("installed {apk} on {serial}"), Value::Null))
}

fn package(ctx: &Context, params: &Map) -> Result<String, UcliError> {
    let given = params.get("pkg").filter(|p| p.truthy()).map(py_str);
    given.or_else(|| ctx.project_root.as_deref().and_then(android_package)).ok_or_else(|| {
        usage_error("no package: pass --pkg, or run inside a project whose Android applicationIdentifier is set")
    })
}

fn run_launch(adb: &mut Adb, ctx: &Context, params: &Map) -> Handled {
    let package = package(ctx, params)?;
    let serial = adb.resolve_serial(ctx)?;
    let output = adb.run_text(
        &strings(&["shell", "monkey", "-p", &package, "-c", "android.intent.category.LAUNCHER", "1"]),
        Some(&serial),
        ADB_TIMEOUT_SECONDS,
    )?;
    if output.contains("monkey aborted") {
        return Err(UcliError::new(format!("{package} has no launchable activity on {serial} (is it installed?)"), EXIT_FAILED));
    }
    Ok(CmdResult::ok(format!("launched {package}"), Value::Null))
}

fn run_stop(adb: &mut Adb, ctx: &Context, params: &Map) -> Handled {
    let package = package(ctx, params)?;
    let serial = adb.resolve_serial(ctx)?;
    adb.run_text(&strings(&["shell", "am", "force-stop", &package]), Some(&serial), ADB_TIMEOUT_SECONDS)?;
    Ok(CmdResult::ok(format!("stopped {package}"), Value::Null))
}

const CRASH_TAGS: [&str; 4] = ["CRASH", "AndroidRuntime", "DEBUG", "libc"];
const LOG_TAGS: [&str; 5] = ["Unity", "CRASH", "AndroidRuntime", "DEBUG", "libc"];

fn run_log(adb: &mut Adb, ctx: &Context, params: &Map) -> Handled {
    let serial = adb.resolve_serial(ctx)?;
    let pattern = match params.get("grep").filter(|g| g.truthy()) {
        Some(expr) => Some(
            crate::regex::compile(&py_str(expr)).map_err(|e| usage_error(format!("--grep: invalid regex ({e})")))?,
        ),
        None => None,
    };
    let safe: String = serial.chars().map(|c| if c.is_ascii_alphanumeric() || "_.-".contains(c) { c } else { '_' }).collect();
    let cursor_key = format!("logcat_cursor_{safe}");
    let new = params.get("new").map(Value::truthy).unwrap_or(false);
    let since = if new { crate::state::load_json(&cursor_key).filter(|v| !v.is_null()) } else { None };
    let since_text = since.as_ref().map(py_str);
    let crash_only = params.get("crash").map(Value::truthy).unwrap_or(false);
    let tags: &[&str] = if crash_only { &CRASH_TAGS } else { &LOG_TAGS };
    let lines = adb.logcat(&serial, since_text.as_deref(), tags)?;
    if new && !lines.is_empty() {
        let stamp = line_timestamp(lines.last().unwrap()).map(Value::Str).or(since.clone()).unwrap_or(Value::Null);
        crate::state::save_json(&cursor_key, &stamp)?;
    }
    let mut shown: Vec<String> = lines.into_iter().filter(|l| pattern.as_ref().map_or(true, |p| p.is_match(l))).collect();
    let keep = match params.get("lines").filter(|l| l.truthy()) {
        Some(v) => crate::output::int_of(v)?.as_i64().unwrap_or(100),
        None => 100,
    };
    shown = py_tail(shown, keep);
    let empty = if new { "no new log lines" } else { "no log lines" };
    let text = crate::output::limit_lines(shown.clone(), Some(ctx.limit.unwrap_or(0))).join("\n");
    let data = Value::List(shown.into_iter().map(Value::Str).collect());
    Ok(CmdResult::ok(if text.is_empty() { empty.to_string() } else { text }, data))
}

/// `items[-n:]` with Python's slice rules (n <= 0 keeps everything from index |n|).
pub fn py_tail<T>(items: Vec<T>, n: i64) -> Vec<T> {
    let len = items.len() as i64;
    let start = if n > 0 { (len - n).max(0) } else { (-n).min(len) };
    let start = if n == 0 { 0 } else { start };
    items.into_iter().skip(start as usize).collect()
}

const PNG_SIGNATURE: &[u8] = b"\x89PNG\r\n\x1a\n";

fn run_shot(adb: &mut Adb, ctx: &Context) -> Handled {
    let serial = adb.resolve_serial(ctx)?;
    let image = adb.run_checked(&strings(&["exec-out", "screencap", "-p"]), Some(&serial), ADB_TIMEOUT_SECONDS)?;
    if !image.starts_with(PNG_SIGNATURE) || image.len() < 24 {
        return Err(UcliError::new("adb screencap did not return a PNG (screen off or locked?)", EXIT_FAILED));
    }
    let width = u32::from_be_bytes(image[16..20].try_into().unwrap());
    let height = u32::from_be_bytes(image[20..24].try_into().unwrap());
    let path = crate::commands::write_shot(&image, ".png").map_err(|e| crash("OSError", crate::bridge::os_error_text(&e)))?;
    let shown = py_path(&path);
    let mut info = Map::new();
    info.insert("path".into(), Value::Str(shown.clone()));
    info.insert("width".into(), Value::Int(width as i64));
    info.insert("height".into(), Value::Int(height as i64));
    info.insert("bytes".into(), Value::Int(image.len() as i64));
    Ok(CmdResult::ok(format!("{shown} {width}x{height} {}", image.len()), Value::Dict(info)))
}

fn run_shell(adb: &mut Adb, ctx: &Context, params: &Map) -> Handled {
    let serial = adb.resolve_serial(ctx)?;
    let words = shlex_split(&params.get("command").map(py_str).unwrap_or_default()).map_err(|m| crash("ValueError", m))?;
    let mut args = vec![String::from("shell")];
    args.extend(words);
    let output = adb.run_text(&args, Some(&serial), ADB_TIMEOUT_SECONDS)?;
    Ok(CmdResult::ok(output.trim_end_matches(json::py_isspace).to_string(), Value::Null))
}

/// `shlex.split(text)` (POSIX mode, no comments).
pub fn shlex_split(text: &str) -> Result<Vec<String>, String> {
    #[derive(PartialEq, Clone, Copy)]
    enum St {
        Ws,
        Word,
        Quote(char),
        Escape(char),
    }
    let mut tokens = Vec::new();
    let mut token = String::new();
    let mut in_token = false;
    let mut state = St::Ws;
    for c in text.chars() {
        match state {
            St::Ws | St::Word => {
                if " \t\r\n".contains(c) {
                    if in_token {
                        tokens.push(std::mem::take(&mut token));
                        in_token = false;
                    }
                    state = St::Ws;
                } else if c == '\\' {
                    in_token = true;
                    state = St::Escape(if state == St::Ws { 'a' } else { 'a' });
                } else if c == '"' || c == '\'' {
                    in_token = true;
                    state = St::Quote(c);
                } else {
                    token.push(c);
                    in_token = true;
                    state = St::Word;
                }
            }
            St::Quote(q) => {
                if c == q {
                    state = St::Word;
                } else if q == '"' && c == '\\' {
                    state = St::Escape('"');
                } else {
                    token.push(c);
                }
            }
            St::Escape(from) => {
                if from == '"' && c != '"' && c != '\\' {
                    token.push('\\');
                }
                token.push(c);
                state = if from == '"' { St::Quote('"') } else { St::Word };
            }
        }
    }
    match state {
        St::Quote(_) => Err("No closing quotation".into()),
        St::Escape(_) => Err("No escaped character".into()),
        _ => {
            if in_token {
                tokens.push(token);
            }
            Ok(tokens)
        }
    }
}

fn agent_define_code(enable: bool) -> String {
    let change = if enable {
        "if (!symbols.Contains(\"UCLI_AGENT\")) { symbols.Add(\"UCLI_AGENT\"); changed = true; }".to_string()
    } else {
        "changed = symbols.RemoveAll(s => s == \"UCLI_AGENT\") > 0;".to_string()
    };
    [
        "var group = UnityEditor.BuildTargetGroup.Android;".to_string(),
        "var symbols = new System.Collections.Generic.List<string>(UnityEditor.PlayerSettings.GetScriptingDefineSymbolsForGroup(group).Split(new[] { ';' }, System.StringSplitOptions.RemoveEmptyEntries));".to_string(),
        "bool changed = false;".to_string(),
        change,
        "if (changed) UnityEditor.PlayerSettings.SetScriptingDefineSymbolsForGroup(group, string.Join(\";\", symbols));".to_string(),
        "return string.Join(\";\", symbols);".to_string(),
    ]
    .join("\n")
}

fn run_agent_define(session: &mut crate::runner::Session, ctx: &Context, params: &Map) -> Handled {
    let switch = params.get("switch").map(py_str).unwrap_or_default();
    if switch != "on" && switch != "off" {
        return Err(usage_error("agent-define takes on or off"));
    }
    let mut request = Map::new();
    request.insert("code".into(), Value::Str(agent_define_code(switch == "on")));
    request.insert("safety_checks".into(), Value::Bool(true));
    let reply = crate::runner::call_tool(session, ctx, &Value::Str("exec".into()), &request, true)?;
    let data = reply.get("data").filter(|d| d.truthy()).cloned().unwrap_or_else(|| Value::Dict(Map::new()));
    let defines = match &data {
        Value::Dict(m) => m.get("result").filter(|r| r.truthy()).map(py_str).unwrap_or_default(),
        _ => String::new(),
    };
    let mut lines = vec![
        format!("UCLI_AGENT {switch}"),
        format!("Android defines: {}", if defines.is_empty() { "(none)" } else { &defines }),
    ];
    if switch == "on" {
        lines.push("note: while UCLI_AGENT is on, release builds refuse to build (Development Build only)".into());
    }
    let list = defines.split(';').filter(|d| !d.is_empty()).map(|d| Value::Str(d.into())).collect();
    let mut out = Map::new();
    out.insert("defines".into(), Value::List(list));
    Ok(CmdResult::ok(lines.join("\n"), Value::Dict(out)))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn shlex_like_python() {
        assert_eq!(shlex_split(r#"a "x\y" 'q w' c\ d"#).unwrap(), vec!["a", "x\\y", "q w", "c d"]);
        assert_eq!(shlex_split("a \"b").unwrap_err(), "No closing quotation");
        assert_eq!(shlex_split("a\\").unwrap_err(), "No escaped character");
    }
}
