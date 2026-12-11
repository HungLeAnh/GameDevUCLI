//! Executes a parsed plain-bridge spec and turns peer failures into UcliErrors (ucli/runner.py).

use crate::bridge::{connect_bridge, BridgeClient};
use crate::context::{
    usage_error, CmdResult, Context, Failure, Outcome, PeerError, PeerKind, UcliError, ERROR_DETAIL_LINES,
    EXIT_FAILED, EXIT_TIMEOUT, EXIT_UNREACHABLE,
};
use crate::json::{fmt_g, py_splitlines, py_str, Map, Value};
use crate::output::{format_result, render};
use crate::registry::Spec;
use std::time::{Duration, Instant};

const DEFAULT_POLL_SECONDS: f64 = 1.0;

/// The one bridge connection of this run (bridge.connect_bridge caches one client per project per process).
pub struct Session {
    client: Option<BridgeClient>,
    pub agent_client: Option<(crate::agent::AgentEndpoint, BridgeClient)>,
    /// The device's agent, through adb forward (one per process, like agent._sessions["device:..."]).
    pub device_client: Option<BridgeClient>,
    pub adb: crate::adb::Adb,
}

impl Session {
    pub fn new() -> Self {
        Session { client: None, agent_client: None, device_client: None, adb: crate::adb::Adb { hint: None } }
    }

    pub fn bridge(&mut self, ctx: &Context) -> Outcome<&mut BridgeClient> {
        if self.client.is_none() {
            self.client = Some(connect_bridge(ctx)?);
        }
        let client = self.client.as_mut().unwrap();
        client.timeout = ctx.timeout;
        Ok(client)
    }

    pub fn close(&mut self) {
        if let Some(client) = self.client.as_mut() {
            client.close();
        }
        self.client = None;
        if let Some((_, client)) = self.agent_client.as_mut() {
            client.close();
        }
        self.agent_client = None;
        if let Some(client) = self.device_client.as_mut() {
            client.close();
        }
        self.device_client = None;
    }
}

pub fn to_ucli_error(exc: PeerError) -> UcliError {
    let details = if exc.data.truthy() {
        py_splitlines(&render(&exc.data, None, Some(ERROR_DETAIL_LINES as i64)))
    } else {
        Vec::new()
    };
    let exit_code = match exc.kind {
        PeerKind::Unreachable => EXIT_UNREACHABLE,
        PeerKind::Timeout => EXIT_TIMEOUT,
        PeerKind::Tool | PeerKind::Protocol => EXIT_FAILED,
    };
    UcliError { message: exc.message, exit_code, details, data: exc.data, kind: crate::context::ErrKind::Ucli }
}

fn converted(failure: Failure) -> UcliError {
    match failure {
        Failure::Ucli(e) => e,
        Failure::Peer(e) => to_ucli_error(e),
    }
}

/// One bridge request; returns the handler's `result` object (runner.request).
pub fn request(session: &mut Session, ctx: &Context, wire_type: &str, params: &Map) -> Result<Map, UcliError> {
    let mut attempt = || -> Outcome<Map> {
        let client = session.bridge(ctx)?;
        client.request(&Value::Str(wire_type.into()), params)
    };
    attempt().map_err(converted)
}

/// The request type and params of a plain bridge spec: its own wire type, or for `call` the type its first
/// argument names.
pub fn bridge_command(spec: &Spec, params: &Map) -> Result<(Value, Map), UcliError> {
    let mut tool_params = params.clone();
    if spec.native {
        return Ok((Value::Str(spec.wire_type.clone()), tool_params));
    }
    let tool = tool_params.remove("tool").unwrap_or(Value::Null);
    if !tool.truthy() {
        return Err(usage_error("no tool given"));
    }
    Ok((tool, tool_params))
}

pub fn run_bridge_spec(session: &mut Session, ctx: &Context, spec: &Spec, params: &Map) -> Result<CmdResult, UcliError> {
    let (tool, tool_params) = bridge_command(spec, params)?;
    let result = call_tool(session, ctx, &tool, &tool_params, true)?;
    result_from_bridge(ctx, spec, &result)
}

/// One bridge request, following a `pending` reply by polling its job until it finishes (runner.call_tool).
pub fn call_tool(session: &mut Session, ctx: &Context, tool: &Value, params: &Map, follow: bool) -> Result<Map, UcliError> {
    let mut attempt = || -> Outcome<Map> {
        let client = session.bridge(ctx)?;
        let result = client.request(tool, params)?;
        if follow {
            await_pending(ctx, client, tool, result)
        } else {
            Ok(result)
        }
    };
    attempt().map_err(converted)
}

pub fn pending_of(result: &Map) -> Option<&Map> {
    result.get("pending").and_then(Value::as_dict)
}

fn await_pending(ctx: &Context, client: &mut BridgeClient, tool: &Value, mut result: Map) -> Outcome<Map> {
    let deadline = Instant::now() + Duration::from_secs_f64(ctx.timeout.max(0.0));
    while let Some(pending) = pending_of(&result) {
        let job_id = pending.get("job_id").cloned().unwrap_or(Value::Null);
        if !job_id.truthy() {
            return Ok(result);
        }
        if Instant::now() >= deadline {
            return Err(PeerError::new(
                PeerKind::Timeout,
                format!("{} job {} still running after {}s", py_str(tool), py_str(&job_id), fmt_g(ctx.timeout)),
            )
            .into());
        }
        let interval = match pending.get("interval_s").filter(|v| v.truthy()) {
            Some(Value::Str(s)) => s.trim().parse::<f64>().unwrap_or(DEFAULT_POLL_SECONDS),
            Some(v) => v.as_f64().unwrap_or(DEFAULT_POLL_SECONDS),
            None => DEFAULT_POLL_SECONDS,
        };
        let poll = pending.get("poll").filter(|v| v.truthy()).cloned().unwrap_or_else(|| tool.clone());
        std::thread::sleep(Duration::from_secs_f64(interval.max(0.0)));
        let mut job = Map::new();
        job.insert("job_id".into(), job_id);
        result = client.request(&poll, &job)?;
    }
    Ok(result)
}

/// Compact render of result.data, or result.message when there is no data.
pub fn result_from_bridge(ctx: &Context, spec: &Spec, result: &Map) -> Result<CmdResult, UcliError> {
    let data = result.get("data").cloned().unwrap_or(Value::Null);
    let message = result.get("message").filter(|m| m.truthy());
    if pending_of(result).is_some() {
        let text = message.map(py_str).unwrap_or_else(|| "job still running".into());
        return Ok(CmdResult::ok(format!("pending: {text}"), data));
    }
    let empty = match &data {
        Value::Null => true,
        Value::Str(s) => s.is_empty(),
        Value::List(l) => l.is_empty(),
        Value::Dict(m) => m.is_empty(),
        _ => false,
    };
    if empty {
        return Ok(CmdResult::ok(message.map(py_str).unwrap_or_else(|| "ok".into()), data));
    }
    let text = format_result(&spec.fmt, &data, ctx)?;
    Ok(CmdResult::ok(text, data))
}
