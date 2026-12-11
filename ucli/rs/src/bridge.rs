//! The wire peer and ucli's Editor bridge client (ucli/framing.py, peer.py, bridge.py): greeting line, 8-byte
//! big-endian framed JSON, the session token, timeouts, and the reload / dropped-connection retry policy.

use crate::context::{Context, Failure, Outcome, PeerError, PeerKind, UcliError, EXIT_UNREACHABLE};
use crate::discovery;
use crate::json::{self, fmt_g, repr_str, Map, Value};
use crate::project;
use std::io::{self, Read, Write};
use std::net::{Shutdown, SocketAddr, TcpStream};
use std::time::{Duration, Instant, SystemTime};

const MAX_FRAME_BYTES: u64 = 64 * 1024 * 1024;
const MAX_HANDSHAKE_BYTES: usize = 256;
/// What tells the two wire peers apart: the name in messages, the greeting prefix, the "not a ..." hint.
#[derive(Clone, Copy)]
pub struct PeerInfo {
    pub name: &'static str,
    pub prefix: &'static str,
    pub hint: &'static str,
}

pub const BRIDGE_PEER: PeerInfo = PeerInfo { name: "bridge", prefix: "WELCOME UCLI-BRIDGE", hint: "a ucli bridge" };
pub const AGENT_PEER: PeerInfo = PeerInfo { name: "agent", prefix: "WELCOME UCLI-AGENT", hint: "a ucli agent" };
const MAX_REQUEST_BYTES: usize = 16 * 1024 * 1024;
const NOT_RUNNING_MESSAGE: &str = "Unity Editor not running for this project";
const DISABLED_MESSAGE: &str = "the ucli bridge is turned off in this Editor (Preferences > ucli > Editor bridge); \
                                turn it on to use ucli here";
const RELOADING_REPLY: &str = "the bridge is reloading";
const RELOADED_WHILE_RUNNING_REPLY: &str =
    "the bridge began a domain reload while the request was running; it may have run";
const MAY_HAVE_RUN_MESSAGE: &str =
    "bridge dropped the connection after the request was sent; it may have run - check before re-running";
const RELOADED_MESSAGE: &str =
    "the Editor began a domain reload while the request was running; it may have run - check before re-running";
const RELOADING_AGAIN_MESSAGE: &str =
    "the Editor began another domain reload before the request could run; nothing ran - run it again";
const TIMED_OUT_WHILE_RUNNING_MESSAGE: &str =
    "the request timed out while it was running in the Editor; it may have run - check before re-running";

/// Tunables of ucli/bridge.py and peer.py. The `UCLI_RS_*` variables exist for the parity test harness, which
/// passes on the values its fixtures patch into the Python module (fast polling).
pub struct Tuning {
    pub poll_interval: f64,
    pub not_running_grace: f64,
    pub reload_stale_after: f64,
    pub reply_margin: f64,
    pub connect_timeout: f64,
}

pub fn tuning() -> Tuning {
    let read = |name: &str, default: f64| {
        std::env::var(name).ok().and_then(|v| v.trim().parse::<f64>().ok()).unwrap_or(default)
    };
    Tuning {
        poll_interval: read("UCLI_RS_POLL_INTERVAL", 0.25),
        not_running_grace: read("UCLI_RS_NOT_RUNNING_GRACE", 5.0),
        reload_stale_after: read("UCLI_RS_RELOAD_STALE_AFTER", 120.0),
        reply_margin: read("UCLI_RS_REPLY_MARGIN", 2.0),
        connect_timeout: read("UCLI_RS_CONNECT_TIMEOUT", 2.0),
    }
}

// ---- OS error text as Python prints it ---------------------------------------------------------------

/// `str(OSError)`: `[WinError N] message` on Windows, `[Errno N] message` elsewhere; `timed out` for a timeout.
pub fn os_error_text(error: &io::Error) -> String {
    if is_timeout(error) {
        return "timed out".into();
    }
    match error.raw_os_error() {
        Some(code) => {
            let full = error.to_string();
            let suffix = format!(" (os error {code})");
            let message = full.strip_suffix(&suffix).unwrap_or(&full);
            let message = message.trim_end_matches(|c: char| c.is_whitespace() || c == '.');
            if cfg!(windows) {
                format!("[WinError {code}] {message}")
            } else {
                format!("[Errno {code}] {message}")
            }
        }
        None => error.to_string(),
    }
}

fn is_timeout(error: &io::Error) -> bool {
    matches!(error.kind(), io::ErrorKind::TimedOut | io::ErrorKind::WouldBlock)
}

fn duration(seconds: f64) -> Duration {
    Duration::from_secs_f64(seconds.max(0.001))
}

// ---- framing -------------------------------------------------------------------------------------------

enum FrameError {
    Closed(String),
    Framing(String),
    Os(io::Error),
}

fn read_handshake(sock: &mut TcpStream) -> Result<String, FrameError> {
    let mut line: Vec<u8> = Vec::new();
    while line.len() < MAX_HANDSHAKE_BYTES {
        let mut byte = [0u8; 1];
        match sock.read(&mut byte) {
            Ok(0) => return Err(FrameError::Closed("connection closed before the handshake line ended".into())),
            Ok(_) => {
                if byte[0] == b'\n' {
                    let text: String =
                        line.iter().map(|b| if b.is_ascii() { *b as char } else { '\u{fffd}' }).collect();
                    return Ok(json::py_strip(&text).to_string());
                }
                line.push(byte[0]);
            }
            Err(e) if e.kind() == io::ErrorKind::Interrupted => continue,
            Err(e) => return Err(FrameError::Os(e)),
        }
    }
    Err(FrameError::Framing("handshake line too long".into()))
}

fn send_frame(sock: &mut TcpStream, payload: &[u8]) -> io::Result<()> {
    let mut frame = Vec::with_capacity(payload.len() + 8);
    frame.extend_from_slice(&(payload.len() as u64).to_be_bytes());
    frame.extend_from_slice(payload);
    sock.write_all(&frame)
}

fn recv_exactly(sock: &mut TcpStream, count: usize) -> Result<Vec<u8>, FrameError> {
    let mut buffer = Vec::with_capacity(count.min(1 << 20));
    let mut chunk = vec![0u8; 65536];
    while buffer.len() < count {
        let want = (count - buffer.len()).min(65536);
        match sock.read(&mut chunk[..want]) {
            Ok(0) => {
                return Err(FrameError::Closed(format!(
                    "connection closed mid-frame ({}/{} bytes)",
                    buffer.len(),
                    count
                )))
            }
            Ok(n) => buffer.extend_from_slice(&chunk[..n]),
            Err(e) if e.kind() == io::ErrorKind::Interrupted => continue,
            Err(e) => return Err(FrameError::Os(e)),
        }
    }
    Ok(buffer)
}

fn recv_frame(sock: &mut TcpStream) -> Result<Vec<u8>, FrameError> {
    let header = recv_exactly(sock, 8)?;
    let length = u64::from_be_bytes(header.try_into().unwrap());
    if length == 0 {
        return Err(FrameError::Framing("zero-length frame".into()));
    }
    if length > MAX_FRAME_BYTES {
        return Err(FrameError::Framing(format!("frame too large ({length} bytes)")));
    }
    recv_exactly(sock, length as usize)
}

// ---- the peer client -----------------------------------------------------------------------------------

#[derive(Debug, Clone)]
pub struct Endpoint {
    pub port: i64,
    pub token: Option<String>,
}

/// What a client needs to wait for the Editor after an unreachable failure (bridge.connect_bridge's `recover`).
#[derive(Clone)]
struct Recover {
    hash: Option<String>,
    port_override: Option<i64>,
}

pub struct BridgeClient {
    peer: PeerInfo,
    pub port: i64,
    pub timeout: f64,
    pub token: Option<String>,
    sock: Option<TcpStream>,
    recover: Option<Recover>,
}

impl BridgeClient {
    fn new(port: i64, timeout: f64, token: Option<String>, recover: Option<Recover>) -> Self {
        BridgeClient { peer: BRIDGE_PEER, port, timeout, token, sock: None, recover }
    }

    /// A client of the in-game agent: same framing and token rule, its own greeting, no reload handling.
    pub fn agent(port: i64, timeout: f64, token: Option<String>) -> Self {
        BridgeClient { peer: AGENT_PEER, port, timeout, token, sock: None, recover: None }
    }

    pub fn close(&mut self) {
        if let Some(sock) = self.sock.take() {
            let _ = sock.shutdown(Shutdown::Both);
        }
    }

    fn connected_socket(&mut self) -> Result<&mut TcpStream, PeerError> {
        if self.sock.is_none() {
            let sock = open_socket(self.port, self.peer)?;
            self.sock = Some(sock);
        }
        Ok(self.sock.as_mut().unwrap())
    }

    /// One send + reply on this client's connection (opened when needed); `wait` = the socket timeout.
    pub fn exchange_once(&mut self, payload: &[u8], wait: Option<f64>) -> Result<Value, PeerError> {
        let peer = self.peer.name;
        let reused = self.sock.is_some();
        let wait = wait.unwrap_or(self.timeout);
        let sock = self.connected_socket()?;
        let mut sent = false;
        let outcome = (|| -> Result<Vec<u8>, FrameError> {
            sock.set_read_timeout(Some(duration(wait))).map_err(FrameError::Os)?;
            sock.set_write_timeout(Some(duration(wait))).map_err(FrameError::Os)?;
            send_frame(sock, payload).map_err(FrameError::Os)?;
            sent = true;
            recv_frame(sock)
        })();
        let raw = match outcome {
            Ok(raw) => raw,
            Err(failure) => {
                self.close();
                let (kind, message) = match failure {
                    FrameError::Os(e) if is_timeout(&e) => {
                        (PeerKind::Timeout, format!("no reply from the {peer} within {}s", fmt_g(wait)))
                    }
                    FrameError::Closed(text) => {
                        (PeerKind::Unreachable, format!("{peer} dropped the connection ({text})"))
                    }
                    FrameError::Framing(text) => (PeerKind::Protocol, format!("bad frame from the {peer}: {text}")),
                    FrameError::Os(e) => {
                        (PeerKind::Unreachable, format!("{peer} connection failed: {}", os_error_text(&e)))
                    }
                };
                return Err(PeerError { kind, message, data: Value::Null, sent, reused });
            }
        };
        parse_reply(&raw, peer)
    }

    pub fn ping(&mut self) -> bool {
        match self.exchange_once(b"ping", None) {
            Ok(reply) => {
                reply.get("status").and_then(Value::as_str) == Some("success")
                    && reply.get("result").and_then(|r| r.get("message")).and_then(Value::as_str) == Some("pong")
            }
            Err(_) => false,
        }
    }

    /// One request; returns the tool's `result` object. Failures: PeerError, or a UcliError for the
    /// "may have run" cases of the retry policy.
    pub fn request(&mut self, type_: &Value, params: &Map) -> Outcome<Map> {
        let mut envelope = Map::new();
        envelope.insert("type".into(), type_.clone());
        envelope.insert("params".into(), Value::Dict(params.clone()));
        if json::dumps(&Value::Dict(envelope.clone()), true).len() > MAX_REQUEST_BYTES {
            return Err(PeerError::new(PeerKind::Protocol, "request is over the bridge's 16 MB limit").into());
        }
        let reply = self.exchange(&envelope)?;
        Ok(unwrap(reply)?)
    }

    fn exchange(&mut self, envelope: &Map) -> Outcome<Value> {
        let reply = match self.send(envelope) {
            Ok(reply) => reply,
            Err(failure) => {
                if failure.kind != PeerKind::Unreachable || self.recover.is_none() {
                    return Err(failure.into());
                }
                return self.after_a_dropped_connection(envelope, failure);
            }
        };
        if timed_out_while_running(&reply) {
            return Err(UcliError::new(TIMED_OUT_WHILE_RUNNING_MESSAGE, EXIT_UNREACHABLE).into());
        }
        match reload_answer(&reply) {
            Some(answer) if self.recover.is_some() => self.after_a_reload_answer(envelope, answer),
            _ => Ok(reply),
        }
    }

    fn after_a_dropped_connection(&mut self, envelope: &Map, failure: PeerError) -> Outcome<Value> {
        self.wait_for_the_editor()?;
        if failure.sent && !failure.reused {
            return Err(UcliError::new(MAY_HAVE_RUN_MESSAGE, EXIT_UNREACHABLE).into());
        }
        Ok(self.send(envelope)?)
    }

    fn after_a_reload_answer(&mut self, envelope: &Map, answer: String) -> Outcome<Value> {
        self.close();
        self.wait_for_the_editor()?;
        if answer == RELOADED_WHILE_RUNNING_REPLY {
            return Err(UcliError::new(RELOADED_MESSAGE, EXIT_UNREACHABLE).into());
        }
        let retried = self.send(envelope)?;
        if reload_answer(&retried).is_some() {
            self.close();
            return Err(PeerError::new(PeerKind::Unreachable, RELOADING_AGAIN_MESSAGE).into());
        }
        Ok(retried)
    }

    fn send(&mut self, envelope: &Map) -> Result<Value, PeerError> {
        let framed = self.framed(envelope);
        let wait = self.timeout + tuning().reply_margin;
        self.exchange_once(&framed, Some(wait))
    }

    fn wait_for_the_editor(&mut self) -> Result<(), Failure> {
        let recover = self.recover.clone().expect("recover is set");
        let endpoint = wait_until_ready(recover.hash.as_deref(), self.timeout)?;
        self.port = recover.port_override.unwrap_or(endpoint.port);
        if endpoint.token.as_deref().map_or(false, |t| !t.is_empty()) {
            self.token = endpoint.token;
        }
        Ok(())
    }

    /// The token goes first: before it is accepted the bridge reads only the first 64 KB of a frame.
    fn framed(&self, envelope: &Map) -> Vec<u8> {
        let mut stamped = Map::new();
        if let Some(token) = self.token.as_deref().filter(|t| !t.is_empty()) {
            stamped.insert("token".into(), Value::Str(token.into()));
        }
        for (k, v) in envelope.iter() {
            stamped.insert(k.clone(), v.clone());
        }
        stamped.insert("timeout_ms".into(), Value::Int((self.timeout * 1000.0).trunc() as i64));
        json::dumps(&Value::Dict(stamped), true).into_bytes()
    }
}

fn open_socket(port: i64, peer: PeerInfo) -> Result<TcpStream, PeerError> {
    let connect_timeout = tuning().connect_timeout;
    let address: SocketAddr = match u16::try_from(port) {
        Ok(p) => SocketAddr::from(([127, 0, 0, 1], p)),
        Err(_) => {
            return Err(PeerError::new(
                PeerKind::Unreachable,
                format!("cannot connect to 127.0.0.1:{port}: port must be 0-65535"),
            ))
        }
    };
    let mut sock = match TcpStream::connect_timeout(&address, duration(connect_timeout)) {
        Ok(sock) => sock,
        Err(e) if is_timeout(&e) => {
            return Err(PeerError::new(PeerKind::Unreachable, format!("timed out connecting to 127.0.0.1:{port}")))
        }
        Err(e) => {
            return Err(PeerError::new(
                PeerKind::Unreachable,
                format!("cannot connect to 127.0.0.1:{port}: {}", os_error_text(&e)),
            ))
        }
    };
    let _ = sock.set_nodelay(true);
    let greeting = sock
        .set_read_timeout(Some(duration(connect_timeout)))
        .map_err(FrameError::Os)
        .and_then(|_| read_handshake(&mut sock));
    let greeting = match greeting {
        Ok(greeting) => greeting,
        Err(failure) => {
            let text = match failure {
                FrameError::Closed(t) | FrameError::Framing(t) => t,
                FrameError::Os(e) => os_error_text(&e),
            };
            return Err(PeerError::new(PeerKind::Unreachable, format!("no handshake from 127.0.0.1:{port}: {text}")));
        }
    };
    if !greeting.starts_with(peer.prefix) {
        let head: String = greeting.chars().take(40).collect();
        return Err(PeerError::new(
            PeerKind::Protocol,
            format!("port {port} is not {} (greeting: {})", peer.hint, repr_str(&head)),
        ));
    }
    Ok(sock)
}

fn parse_reply(raw: &[u8], peer: &str) -> Result<Value, PeerError> {
    let text = match std::str::from_utf8(raw) {
        Ok(text) => text,
        Err(e) => {
            return Err(PeerError::new(
                PeerKind::Protocol,
                format!("{peer} sent invalid JSON: 'utf-8' codec can't decode bytes: {e}"),
            ))
        }
    };
    match json::loads(text) {
        Ok(reply @ Value::Dict(_)) => Ok(reply),
        Ok(_) => Err(PeerError::new(PeerKind::Protocol, format!("{peer} reply is not a JSON object"))),
        Err(e) => Err(PeerError::new(PeerKind::Protocol, format!("{peer} sent invalid JSON: {e}"))),
    }
}

/// peer.unwrap: the reply's `result` object, or the failure it reports.
pub fn unwrap(reply: Value) -> Result<Map, PeerError> {
    if reply.get("status").and_then(Value::as_str) == Some("error") {
        let error = reply.get("error").filter(|e| e.truthy()).map(json::py_str);
        return Err(PeerError::new(PeerKind::Tool, error.unwrap_or_else(|| "the peer reported an error".into())));
    }
    let Some(Value::Dict(result)) = reply.get("result") else {
        return Err(PeerError::new(PeerKind::Protocol, "reply has no result object"));
    };
    if result.get("success") == Some(&Value::Bool(false)) {
        let message = [result.get("error"), result.get("message")]
            .into_iter()
            .flatten()
            .find(|v| v.truthy())
            .map(json::py_str)
            .unwrap_or_else(|| "tool failed".into());
        let mut failure = PeerError::new(PeerKind::Tool, message);
        failure.data = result.get("data").cloned().unwrap_or(Value::Null);
        return Err(failure);
    }
    Ok(result.clone())
}

fn failed_result_error(reply: &Value) -> Option<&Value> {
    match reply.get("result") {
        Some(result @ Value::Dict(_)) if result.get("success") == Some(&Value::Bool(false)) => result.get("error"),
        _ => None,
    }
}

/// BridgeRequest.TimedOutWhileRunningFormat:
/// `timed out after <N> ms while the request was running on the Editor's main thread; it may have run`.
fn timed_out_while_running(reply: &Value) -> bool {
    let Some(Value::Str(error)) = failed_result_error(reply) else { return false };
    let Some(rest) = error.strip_prefix("timed out after ") else { return false };
    let digits = rest.chars().take_while(|c| c.is_ascii_digit()).count();
    digits > 0
        && &rest[digits..] == " ms while the request was running on the Editor's main thread; it may have run"
}

fn reload_answer(reply: &Value) -> Option<String> {
    match failed_result_error(reply) {
        Some(Value::Str(error)) if error == RELOADING_REPLY || error == RELOADED_WHILE_RUNNING_REPLY => {
            Some(error.clone())
        }
        _ => None,
    }
}

// ---- finding the bridge ----------------------------------------------------------------------------------

fn project_hash_of(ctx: &Context) -> Option<String> {
    ctx.project_root.as_ref().map(|root| project::project_hash(&project::data_path(root)))
}

/// Find this project's bridge through its discovery file (`--port` overrides the port; the token still comes
/// from the file) and wait out a reload.
pub fn connect_bridge(ctx: &Context) -> Outcome<BridgeClient> {
    let hash = project_hash_of(ctx);
    let endpoint = discover(ctx, hash.as_deref())?;
    let recover = Recover { hash, port_override: ctx.port };
    Ok(BridgeClient::new(endpoint.port, ctx.timeout, endpoint.token, Some(recover)))
}

fn discover(ctx: &Context, hash: Option<&str>) -> Outcome<Endpoint> {
    let Some(hash) = hash else {
        return Err(UcliError::new("not inside a Unity project (use --project)", EXIT_UNREACHABLE).into());
    };
    let found = discovery::read_discovery(hash);
    if let Some(port) = ctx.port {
        return Ok(Endpoint { port, token: found.map(|f| f.token) });
    }
    if let Some(found) = &found {
        if !found.reloading {
            return Ok(Endpoint { port: found.port, token: Some(found.token.clone()) });
        }
    }
    wait_until_ready(Some(hash), ctx.timeout)
}

/// Poll the discovery file until it names a bridge that is not reloading AND answers a ping (bridge.py).
pub fn wait_until_ready(hash: Option<&str>, timeout: f64) -> Outcome<Endpoint> {
    let tune = tuning();
    let started = Instant::now();
    let mut saw_reloading = false;
    loop {
        let found = hash.and_then(discovery::read_discovery);
        if found.is_none() {
            if let Some(hash) = hash {
                if discovery::is_disabled(hash) {
                    return Err(UcliError::new(DISABLED_MESSAGE, EXIT_UNREACHABLE).into());
                }
            }
        }
        if let Some(found) = &found {
            saw_reloading = saw_reloading || found.reloading;
            if found.reloading {
                fail_if_reload_is_stale(found, tune.reload_stale_after)?;
            } else if answers_ping(found.port) {
                return Ok(Endpoint { port: found.port, token: Some(found.token.clone()) });
            }
        }
        let elapsed = started.elapsed().as_secs_f64();
        if !saw_reloading && elapsed >= tune.not_running_grace {
            return Err(UcliError::new(NOT_RUNNING_MESSAGE, EXIT_UNREACHABLE).into());
        }
        if elapsed >= timeout {
            return Err(PeerError::new(
                PeerKind::Timeout,
                format!("Unity Editor did not become ready within {}s", fmt_g(timeout)),
            )
            .into());
        }
        std::thread::sleep(duration(tune.poll_interval));
    }
}

fn fail_if_reload_is_stale(found: &discovery::BridgeDiscovery, stale_after: f64) -> Result<(), UcliError> {
    let Some(since) = found.reloading_since else { return Ok(()) };
    let now = SystemTime::now().duration_since(SystemTime::UNIX_EPOCH).map(|d| d.as_secs_f64()).unwrap_or(0.0);
    let age = now - since;
    if age > stale_after {
        return Err(UcliError::new(
            format!(
                "the Editor began a domain reload {age:.0}s ago and its ucli bridge has not come back; \
                 if com.gamedev.ucli was removed or downgraded, reinstall it, otherwise restart the Editor"
            ),
            EXIT_UNREACHABLE,
        ));
    }
    Ok(())
}

pub fn answers_ping(port: i64) -> bool {
    let mut probe = BridgeClient::new(port, tuning().connect_timeout, None, None);
    let alive = probe.ping();
    probe.close();
    alive
}

/// Whether the bridge on `port` takes `token`: `status` is a read-only wire type, so it is the probe.
pub fn token_accepted(port: i64, token: &str) -> Result<bool, UcliError> {
    let mut probe = BridgeClient::new(port, tuning().connect_timeout, Some(token.to_string()), None);
    let outcome = probe.request(&Value::Str("status".into()), &Map::new());
    probe.close();
    match outcome {
        Ok(_) => Ok(true),
        Err(Failure::Peer(failure)) => Ok(!failure.message.contains("bridge token")),
        Err(Failure::Ucli(e)) => Err(e),
    }
}
