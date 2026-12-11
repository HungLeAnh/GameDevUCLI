//! ucli-rs: the Rust build of ucli. Global flags, command resolution, dispatch, output and exit codes
//! (ucli/cli.py). Plain bridge commands, `status` and `help` are ported; every other command says it is not.

mod adb;
mod agent;
mod args;
mod bridge;
mod commands;
mod difflib;
mod context;
mod discovery;
mod handlers;
mod json;
mod offline;
mod output;
mod paths;
mod project;
mod projconfig;
mod regex;
mod registry;
mod runner;
mod state;
mod testhook;
mod toml;
mod util;
mod xml;

use context::{usage_error, CmdResult, Context, UcliError, ERROR_DETAIL_LINES, EXIT_UNREACHABLE};
use json::{Map, Value};
use registry::Spec;
use runner::Session;
use std::io::Write;
use std::path::Path;

fn main() {
    let argv: Vec<String> = std::env::args_os().skip(1).map(|a| a.to_string_lossy().into_owned()).collect();
    let code = run(&argv);
    std::process::exit(code);
}

fn run(argv: &[String]) -> i32 {
    let mut session = Session::new();
    let code = match execute(argv, &mut session) {
        Ok((ctx, result)) => emit(&ctx, &result),
        Err(error) => report_failure(&error),
    };
    session.close();
    code
}

fn execute(argv: &[String], session: &mut Session) -> Result<(Context, CmdResult), UcliError> {
    let (mut ctx, rest) = parse_globals(argv)?;
    let rest = help_request(&rest).unwrap_or(rest);
    let (spec, rest) = registry::resolve(&rest)?;
    let params = args::parse_params(spec, &rest)?;
    if let Some(timeout) = spec.default_timeout.filter(|t| *t != 0.0) {
        if !ctx.timeout_explicit {
            ctx.timeout = timeout;
        }
    }
    let result = dispatch(session, &ctx, spec, &params)?;
    Ok((ctx, result))
}

fn dispatch(session: &mut Session, ctx: &Context, spec: &Spec, params: &Map) -> Result<CmdResult, UcliError> {
    commands::execute(session, ctx, spec, params, false)
}

// ---- global flags ------------------------------------------------------------------------------------

/// `<group> [action] ... --help|-h` (before a bare `--`) means `help <group>`; alone it means `help`.
fn help_request(rest: &[String]) -> Option<Vec<String>> {
    let head = match rest.iter().position(|t| t == "--") {
        Some(cut) => &rest[..cut],
        None => rest,
    };
    if !head.iter().any(|t| t == "--help" || t == "-h") {
        return None;
    }
    let mut request = vec!["help".to_string()];
    if let Some(word) = head.iter().find(|t| !t.starts_with('-')) {
        request.push(word.clone());
    }
    Some(request)
}

/// Pull global flags out of argv wherever they appear (until a bare `--`); returns the rest.
fn parse_globals(argv: &[String]) -> Result<(Context, Vec<String>), UcliError> {
    let mut ctx = Context { device: std::env::var("UCLI_TARGET").as_deref() == Ok("device"), ..Context::default() };
    let mut project_arg: Option<String> = std::env::var_os("UCLI_PROJECT").map(|v| v.to_string_lossy().into_owned());
    let mut rest = Vec::new();
    let mut tokens: std::collections::VecDeque<String> = argv.iter().cloned().collect();
    while let Some(token) = tokens.pop_front() {
        let (name, inline) = if token.starts_with("--") {
            match token.split_once('=') {
                Some((n, v)) => (n.to_string(), Some(v.to_string())),
                None => (token.clone(), None),
            }
        } else {
            (token.clone(), None)
        };
        if token == "--" {
            rest.push(token);
            rest.extend(tokens.drain(..));
            break;
        }
        match name.as_str() {
            "--json" => ctx.json = true,
            "-q" | "--quiet" => ctx.quiet = true,
            "--verbose" => ctx.verbose = true,
            "--max-chars" | "--limit" | "--port" | "--timeout" | "--fields" | "--project" => {
                let value = match inline {
                    Some(v) => v,
                    None => tokens.pop_front().ok_or_else(|| usage_error(format!("{name} needs a value")))?,
                };
                assign_global(&mut ctx, &mut project_arg, &name, value)?;
            }
            "-d" | "--device" => {
                ctx.device = true;
                ctx.device_serial = match inline {
                    Some(v) => Some(v),
                    None => match tokens.front() {
                        Some(next) if !next.starts_with('-') && !registry::is_group_word(next) => tokens.pop_front(),
                        _ => None,
                    },
                };
            }
            _ => rest.push(token),
        }
    }
    ctx.project_root = resolve_project_root(project_arg.as_deref())?;
    Ok((ctx, rest))
}

fn assign_global(ctx: &mut Context, project_arg: &mut Option<String>, name: &str, value: String) -> Result<(), UcliError> {
    let invalid = || usage_error(format!("{name}: invalid value '{value}'"));
    let int = || match args::py_int(&value) {
        Some(Value::Int(n)) => Ok(n),
        _ => Err(invalid()),
    };
    match name {
        "--project" => *project_arg = Some(value.clone()),
        "--max-chars" => ctx.max_chars = Some(int()?),
        "--limit" => ctx.limit = Some(int()?),
        "--port" => ctx.port = Some(int()?),
        "--timeout" => {
            ctx.timeout = args::py_float(&value).ok_or_else(invalid)?;
            ctx.timeout_explicit = true;
        }
        "--fields" => ctx.fields = Some(value.split(',').filter(|f| !f.is_empty()).map(str::to_string).collect()),
        _ => {}
    }
    Ok(())
}

fn resolve_project_root(project_arg: Option<&str>) -> Result<Option<std::path::PathBuf>, UcliError> {
    match project_arg {
        None => {
            let cwd = std::env::current_dir().unwrap_or_default();
            Ok(project::find_project_root(&cwd))
        }
        Some(arg) => match project::find_project_root(Path::new(arg)) {
            Some(root) => Ok(Some(root)),
            None => Err(UcliError::new(format!("not a Unity project: {arg}"), EXIT_UNREACHABLE)),
        },
    }
}

// ---- status / help -----------------------------------------------------------------------------------

pub(crate) fn run_status(session: &mut Session, ctx: &Context) -> Result<CmdResult, UcliError> {
    let result = runner::request(session, ctx, "status", &Map::new())?;
    let state = result.get("data").filter(|d| d.truthy()).cloned().unwrap_or_else(|| Value::Dict(Map::new()));
    let port = session.bridge(ctx).map(|c| c.port).ok();
    Ok(CmdResult::ok(output::editor_state_line(&state, port)?, state))
}

pub(crate) fn run_help(params: &Map) -> Result<CmdResult, UcliError> {
    if params.get("markdown").map(Value::truthy).unwrap_or(false) {
        return Ok(CmdResult::ok(markdown_reference(), Value::Null));
    }
    let text = match params.get("group").filter(|g| !g.is_null()) {
        None => registry::groups().iter().map(|g| group_line(g)).collect::<Vec<_>>().join("\n"),
        Some(group) => {
            let group = json::py_str(group);
            let specs = registry::specs_of(&group);
            if specs.is_empty() {
                return Err(usage_error(format!("unknown group '{group}' (see: ucli help)")));
            }
            specs.iter().map(|s| spec_line(s)).collect::<Vec<_>>().join("\n")
        }
    };
    Ok(CmdResult::ok(text, Value::Null))
}

fn group_line(group: &str) -> String {
    let specs = registry::specs_of(group);
    let bare_help = specs.iter().find(|s| s.name.is_none()).map(|s| s.help.clone()).unwrap_or_default();
    let actions = specs.iter().filter_map(|s| s.name.clone()).collect::<Vec<_>>().join(", ");
    let summary = [bare_help, actions].into_iter().filter(|p| !p.is_empty()).collect::<Vec<_>>().join(" | ");
    let pad = 10usize.saturating_sub(group.chars().count());
    format!("{group}{} {summary}", " ".repeat(pad))
}

fn spec_line(spec: &Spec) -> String {
    let usage = registry::usage_line(spec);
    if spec.help.is_empty() {
        usage
    } else {
        format!("{usage}  - {}", spec.help)
    }
}

fn markdown_reference() -> String {
    let mut lines: Vec<String> = vec![
        "# ucli command reference".into(),
        String::new(),
        "Generated by `ucli help --markdown` from the command registry.".into(),
        String::new(),
    ];
    let mut groups = registry::groups();
    groups.sort();
    for group in groups {
        lines.push(format!("## `{group}`"));
        lines.push(String::new());
        for spec in registry::specs_of(group) {
            let summary = if spec.help.is_empty() { String::new() } else { format!(" - {}", spec.help) };
            lines.push(format!("- `{}`{summary}", registry::usage_line(spec)));
            for arg in spec.args.iter().filter(|a| !a.help.is_empty()) {
                lines.push(format!("  - `{}`: {}", arg.name, arg.help));
            }
        }
        lines.push(String::new());
    }
    format!("{}\n", lines.join("\n").trim_end())
}

// ---- output ------------------------------------------------------------------------------------------

fn emit(ctx: &Context, result: &CmdResult) -> i32 {
    let text = if ctx.json && !result.data.is_null() { json::dumps(&result.data, false) } else { result.text.clone() };
    let text = output::truncate(&text, ctx.max_chars);
    if !text.is_empty() && !(ctx.quiet && result.ok) {
        print_line(&text);
    }
    result.exit_code
}

fn report_failure(error: &UcliError) -> i32 {
    let mut text = format!("error: {}", error.message);
    for line in error.details.iter().take(ERROR_DETAIL_LINES) {
        text.push('\n');
        text.push_str(line);
    }
    print_line(&text);
    error.exit_code
}

/// `print(text, file=sys.stderr)`: one line on stderr, `\n` written as `\r\n` on Windows.
pub(crate) fn eprint_line(text: &str) {
    let line = util::text_mode(&format!("{text}\n"));
    let stderr = std::io::stderr();
    let mut lock = stderr.lock();
    let _ = lock.write_all(line.as_bytes());
    let _ = lock.flush();
}

/// `print(text)` on a text-mode stdout: one trailing newline, `\n` written as `\r\n` on Windows.
pub(crate) fn print_line(text: &str) {
    let mut line = format!("{text}\n");
    if cfg!(windows) {
        line = line.replace('\n', "\r\n");
    }
    let stdout = std::io::stdout();
    let mut lock = stdout.lock();
    let _ = lock.write_all(line.as_bytes());
    let _ = lock.flush();
}
