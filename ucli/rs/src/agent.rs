//! The in-game UcliAgent client and route resolution (ucli/agent.py, route.py, runner.call_agent).
//! Editor target only: the device target (`-d`, adb forward) belongs to a later slice.

use crate::bridge::{unwrap, BridgeClient};
use crate::context::{Context, PeerError, PeerKind, UcliError, EXIT_UNREACHABLE};
use crate::json::{self, Map, Value};
use crate::registry::Spec;
use crate::runner::{to_ucli_error, Session};

const REPLY_MARGIN_SECONDS: f64 = 2.0;
const MAX_REQUEST_BYTES: usize = 1024 * 1024;
const NO_AGENT_MESSAGE: &str = "no ucli agent: the Editor is not in Play mode (or com.gamedev.ucli is not installed)";

#[derive(Clone, PartialEq)]
pub struct AgentEndpoint {
    pub port: i64,
    pub token: Option<String>,
}

/// Port and token from this project's agent port file; None when it is missing or malformed.
pub fn agent_endpoint(ctx: &Context) -> Option<AgentEndpoint> {
    let root = ctx.project_root.as_ref()?;
    let hash = crate::project::project_hash(&crate::project::data_path(root));
    let path = crate::discovery::state_dir().join(format!("agent-{hash}.json"));
    let bytes = std::fs::read(path).ok()?;
    let payload = json::loads(std::str::from_utf8(&bytes).ok()?).ok()?;
    let Value::Dict(map) = payload else { return None };
    let port = match map.get("port") {
        Some(Value::Int(p)) if 0 < *p && *p < 65536 => *p,
        _ => return None,
    };
    let token = map.get("token").and_then(Value::as_str).filter(|t| !t.is_empty()).map(str::to_string);
    Some(AgentEndpoint { port, token })
}

impl Session {
    /// The agent of this project's playing Editor; one client per process, replaced when the port file changes.
    pub fn agent(&mut self, ctx: &Context) -> Result<&mut BridgeClient, UcliError> {
        if ctx.device {
            if self.device_client.is_none() {
                let client = crate::adb::connect_device_agent(ctx, &mut self.adb)?;
                self.device_client = Some(client);
            }
            let client = self.device_client.as_mut().unwrap();
            client.timeout = ctx.timeout;
            return Ok(client);
        }
        let Some(endpoint) = agent_endpoint(ctx) else {
            return Err(UcliError::new(NO_AGENT_MESSAGE, EXIT_UNREACHABLE));
        };
        let stale = match &self.agent_client {
            Some((known, _)) => *known != endpoint,
            None => true,
        };
        if stale {
            if let Some((_, mut old)) = self.agent_client.take() {
                old.close();
            }
            let client = BridgeClient::agent(endpoint.port, ctx.timeout, endpoint.token.clone());
            self.agent_client = Some((endpoint, client));
        }
        let (_, client) = self.agent_client.as_mut().unwrap();
        client.timeout = ctx.timeout;
        Ok(client)
    }
}

/// True when this project's port file names an agent that answers a ping.
pub fn is_live(session: &mut Session, ctx: &Context) -> Result<bool, UcliError> {
    if agent_endpoint(ctx).is_none() {
        return Ok(false);
    }
    let client = session.agent(ctx)?;
    let reachable = client.ping();
    client.close();
    Ok(reachable)
}

/// Agent-only specs (and the device target) go to the agent; the others while it answers, else to the bridge.
pub fn runs_on_agent(session: &mut Session, ctx: &Context, spec: &Spec) -> Result<bool, UcliError> {
    if spec.route == "agent" || ctx.device {
        return Ok(true);
    }
    is_live(session, ctx)
}

/// One agent op (AgentClient.request): the token first, the op's time budget as `timeout_ms`.
fn request(client: &mut BridgeClient, op: &str, params: &Map, wait: Option<f64>) -> Result<Map, PeerError> {
    let budget = wait.unwrap_or(client.timeout);
    let mut envelope = Map::new();
    if let Some(token) = client.token.clone().filter(|t| !t.is_empty()) {
        envelope.insert("token".into(), Value::Str(token));
    }
    envelope.insert("type".into(), Value::Str(op.into()));
    envelope.insert("params".into(), Value::Dict(params.clone()));
    envelope.insert("timeout_ms".into(), Value::Int((budget * 1000.0).trunc() as i64));
    let payload = json::dumps(&Value::Dict(envelope), true);
    if payload.len() > MAX_REQUEST_BYTES {
        return Err(PeerError::new(
            PeerKind::Protocol,
            format!("request of {} bytes is over the agent's 1 MB limit", payload.len()),
        ));
    }
    unwrap(client.exchange_once(payload.as_bytes(), Some(budget + REPLY_MARGIN_SECONDS))?)
}

/// runner.call_agent: the op's `result` object. An agent that does not answer is exit 3, like a missing one.
pub fn call_agent(session: &mut Session, ctx: &Context, op: &str, params: &Map, wait: Option<f64>) -> Result<Map, UcliError> {
    let client = session.agent(ctx)?;
    let port = client.port;
    request(client, op, params, wait).map_err(|exc| {
        if exc.kind == PeerKind::Unreachable {
            UcliError::new(format!("no ucli agent answering on 127.0.0.1:{port} ({})", exc.message), EXIT_UNREACHABLE)
        } else {
            to_ucli_error(exc)
        }
    })
}

/// runner.call_agent_data: the reply's `data` (an empty dict when the op sent none).
pub fn call_agent_data(session: &mut Session, ctx: &Context, op: &str, params: &Map, wait: Option<f64>) -> Result<Value, UcliError> {
    let result = call_agent(session, ctx, op, params, wait)?;
    Ok(result.get("data").filter(|d| d.truthy()).cloned().unwrap_or_else(|| Value::Dict(Map::new())))
}
