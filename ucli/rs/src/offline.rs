//! Commands that need no Editor, or that start one (groups/offline.py, doctor.py) and the modules under them:
//! files.py (guid lookup, rg or a byte scan), i2.py (localization sources), editors.py (installed Editors, the
//! lockfile, batch runs), editorlog.py (Editor.log), nunit.py. The parity harness can route `files.find_rg`,
//! `files.run_rg` and the `editors` process starters to a test's fakes (testhook).

use crate::context::{
    crash, usage_error, CmdResult, Context, ErrKind, UcliError, EXIT_COMPILE_ERRORS, EXIT_FAILED, EXIT_TIMEOUT,
    EXIT_UNREACHABLE,
};
use crate::json::{self, fmt_g, py_splitlines, py_str, Map, Value};
use crate::output::limit_lines;
use crate::paths::py_path;
use crate::runner::Session;
use crate::testhook;
use crate::util;
use std::path::{Path, PathBuf};

type Handled = Result<CmdResult, UcliError>;

fn require_root(ctx: &Context) -> Result<PathBuf, UcliError> {
    ctx.project_root.clone().ok_or_else(|| UcliError::new("not inside a Unity project (use --project)", EXIT_UNREACHABLE))
}

fn search_roots(root: &Path) -> Vec<PathBuf> {
    vec![root.join("Assets"), root.join("Packages")]
}

fn as_posix(path: &Path) -> String {
    py_path(path).replace('\\', "/")
}

pub fn run(session: &mut Session, ctx: &Context, handler: &str, params: &Map) -> Option<Handled> {
    Some(match handler {
        "run_refs" => run_refs(ctx, params),
        "run_loc" => run_loc(ctx, params),
        "run_elog" => run_elog(ctx, params),
        "run_editors" => run_editors(ctx),
        "run_open" => run_open(ctx),
        "run_close" => run_close(session, ctx),
        "run_batch_command" => run_batch_command(ctx, params),
        "run_batch_tests" => run_batch_tests(ctx, params),
        "run_batch_build" => run_batch_build(ctx, params),
        "run_doctor" => run_doctor(session, ctx),
        _ => return None,
    })
}

// ---- files.py ----------------------------------------------------------------------------------------------

const REFERENCE_GLOBS: [&str; 14] = [
    "*.unity", "*.prefab", "*.asset", "*.mat", "*.controller", "*.anim", "*.overrideController", "*.playable",
    "*.spriteatlas", "*.guiskin", "*.mask", "*.lighting", "*.shadergraph", "*.vfx",
];

/// The `guid:` of a `.meta` file: `^guid:\s*([0-9a-f]{32})\s*$` (multiline).
fn find_guid(meta_path: &Path) -> Result<String, UcliError> {
    let bytes = std::fs::read(meta_path).map_err(|e| {
        UcliError::new(format!("cannot read {}: {}", py_path(meta_path), util::strerror(&e)), EXIT_FAILED)
    })?;
    let bytes = bytes.strip_prefix(b"\xef\xbb\xbf").unwrap_or(&bytes);
    let text = String::from_utf8_lossy(bytes).replace("\r\n", "\n").replace('\r', "\n");
    let chars: Vec<char> = text.chars().collect();
    let mut start = 0;
    loop {
        if chars[start..].starts_with(&['g', 'u', 'i', 'd', ':']) {
            let mut i = start + 5;
            while i < chars.len() && json::py_isspace(chars[i]) {
                i += 1;
            }
            let hex = chars[i..].iter().take(32).filter(|c| c.is_ascii_digit() || ('a'..='f').contains(c)).count();
            if hex == 32 && i + 32 <= chars.len() {
                let after = &chars[i + 32..];
                let ws = after.iter().take_while(|c| json::py_isspace(**c)).count();
                if ws == after.len() || after[..ws].contains(&'\n') || after.get(ws) == Some(&'\n') {
                    return Ok(chars[i..i + 32].iter().collect());
                }
            }
        }
        match chars[start..].iter().position(|c| *c == '\n') {
            Some(nl) => start += nl + 1,
            None => break,
        }
    }
    Err(UcliError::new(format!("no guid in {}", py_path(meta_path)), EXIT_FAILED))
}

fn find_rg() -> Result<Option<String>, UcliError> {
    if testhook::patched("files.find_rg") {
        return Ok(testhook::call("files.find_rg", vec![])?.as_str().map(str::to_string));
    }
    crate::adb::which("rg")
}

struct RgOutput {
    code: i64,
    stdout: Vec<u8>,
    stderr: Vec<u8>,
}

fn run_rg(args: Vec<String>) -> Result<RgOutput, UcliError> {
    if testhook::patched("files.run_rg") {
        let reply = testhook::call("files.run_rg", vec![Value::List(args.into_iter().map(Value::Str).collect())])?;
        let raw = |key: &str| reply.get(key).and_then(Value::as_str).and_then(|t| util::b64decode_strict(t).ok()).unwrap_or_default();
        return Ok(RgOutput { code: reply.get("returncode").and_then(Value::as_i64).unwrap_or(0), stdout: raw("stdout"), stderr: raw("stderr") });
    }
    let mut command = vec![String::from("rg")];
    command.extend(args);
    match util::run_process(&command, Some(120.0), true) {
        Ok(done) => Ok(RgOutput { code: done.code as i64, stdout: done.stdout, stderr: done.stderr }),
        Err(util::ProcessError::Timeout) => Err(UcliError::new("rg timed out after 120s", EXIT_FAILED)),
        Err(util::ProcessError::Os(e)) => {
            Err(UcliError::new(format!("cannot run rg: {}", crate::bridge::os_error_text(&e)), EXIT_FAILED))
        }
    }
}

/// Sorted forward-slash paths of the files under `roots` (matching `globs`) that contain `pattern`.
fn files_containing(pattern: &str, globs: &[String], roots: &[PathBuf], head_bytes: Option<usize>) -> Result<Vec<String>, UcliError> {
    let existing: Vec<&PathBuf> = roots.iter().filter(|r| r.is_dir()).collect();
    if existing.is_empty() {
        return Ok(Vec::new());
    }
    if find_rg()?.is_some() {
        let mut args: Vec<String> = ["-l", "--fixed-strings", "--no-ignore", "--no-messages"].iter().map(|s| s.to_string()).collect();
        for glob in globs {
            args.push("-g".into());
            args.push(glob.clone());
        }
        args.push("-e".into());
        args.push(pattern.into());
        args.push("--".into());
        args.extend(existing.iter().map(|r| py_path(r)));
        let process = run_rg(args)?;
        if process.code != 0 && process.code != 1 && process.stdout.is_empty() {
            let err = String::from_utf8_lossy(&process.stderr).into_owned();
            let lines = py_splitlines(json::py_strip(&err));
            let first = lines.first().cloned().unwrap_or_else(|| format!("exit {}", process.code));
            return Err(UcliError::new(format!("rg failed: {first}"), EXIT_FAILED));
        }
        let out = String::from_utf8_lossy(&process.stdout).into_owned();
        let mut lines: Vec<String> = py_splitlines(&out).into_iter().filter(|l| !l.is_empty()).map(|l| l.replace('\\', "/")).collect();
        lines.sort();
        return Ok(lines);
    }
    let mut candidates = Vec::new();
    for root in existing {
        walk(root, globs, &mut candidates);
    }
    // read and search the candidates on 16 threads, like the Python scan's thread pool
    let next = std::sync::atomic::AtomicUsize::new(0);
    let hits: Vec<Vec<usize>> = std::thread::scope(|scope| {
        let workers: Vec<_> = (0..16)
            .map(|_| {
                scope.spawn(|| {
                    let mut mine = Vec::new();
                    loop {
                        let i = next.fetch_add(1, std::sync::atomic::Ordering::Relaxed);
                        if i >= candidates.len() {
                            return mine;
                        }
                        if file_contains(&candidates[i], pattern.as_bytes(), head_bytes) {
                            mine.push(i);
                        }
                    }
                })
            })
            .collect();
        workers.into_iter().map(|w| w.join().unwrap_or_default()).collect()
    });
    let mut found: Vec<String> = hits.into_iter().flatten().map(|i| as_posix(&candidates[i])).collect();
    found.sort();
    Ok(found)
}

fn glob_matches(globs: &[String], name: &str) -> bool {
    let plain = globs.iter().all(|g| g.starts_with("*.") && !g[1..].contains(['*', '?', '[']));
    if plain {
        return globs.iter().any(|g| name.ends_with(&g[1..]));
    }
    globs.iter().any(|g| fnmatch(name, g))
}

/// `fnmatch.fnmatch` (case-insensitive on Windows, like os.path.normcase).
fn fnmatch(name: &str, pattern: &str) -> bool {
    let norm = |s: &str| if cfg!(windows) { s.to_lowercase().replace('/', "\\") } else { s.to_string() };
    let (name, pattern): (Vec<char>, Vec<char>) = (norm(name).chars().collect(), norm(pattern).chars().collect());
    fn m(n: &[char], p: &[char]) -> bool {
        match p.first() {
            None => n.is_empty(),
            Some('*') => (0..=n.len()).any(|k| m(&n[k..], &p[1..])),
            Some('?') => !n.is_empty() && m(&n[1..], &p[1..]),
            Some('[') => {
                let Some(close) = p.iter().skip(2).position(|c| *c == ']').map(|i| i + 2) else {
                    return !n.is_empty() && n[0] == '[' && m(&n[1..], &p[1..]);
                };
                if n.is_empty() {
                    return false;
                }
                let mut set = &p[1..close];
                let negate = set.first() == Some(&'!');
                if negate {
                    set = &set[1..];
                }
                let mut hit = false;
                let mut i = 0;
                while i < set.len() {
                    if i + 2 < set.len() && set[i + 1] == '-' {
                        hit |= set[i] <= n[0] && n[0] <= set[i + 2];
                        i += 3;
                    } else {
                        hit |= set[i] == n[0];
                        i += 1;
                    }
                }
                hit != negate && m(&n[1..], &p[close + 1..])
            }
            Some(c) => !n.is_empty() && n[0] == *c && m(&n[1..], &p[1..]),
        }
    }
    m(&name, &pattern)
}

/// os.walk with hidden (`.x`) and `x~` folders skipped, as Unity does: the files whose names match the globs.
fn walk(folder: &Path, globs: &[String], out: &mut Vec<PathBuf>) {
    let Ok(entries) = std::fs::read_dir(folder) else { return };
    let mut dirs = Vec::new();
    for entry in entries.flatten() {
        let name = entry.file_name().to_string_lossy().into_owned();
        let path = folder.join(&name);
        let is_dir = entry.file_type().map(|t| t.is_dir() || (t.is_symlink() && path.is_dir())).unwrap_or(false);
        if is_dir {
            if !name.starts_with('.') && !name.ends_with('~') {
                dirs.push(path);
            }
        } else if glob_matches(globs, &name) {
            out.push(path);
        }
    }
    for dir in dirs {
        walk(&dir, globs, out);
    }
}

fn file_contains(path: &Path, pattern: &[u8], head: Option<usize>) -> bool {
    let data = match head {
        None => match std::fs::read(path) {
            Ok(d) => d,
            Err(_) => return false,
        },
        Some(limit) => {
            use std::io::Read;
            let Ok(file) = std::fs::File::open(path) else { return false };
            let mut data = Vec::new();
            if file.take(limit as u64).read_to_end(&mut data).is_err() {
                return false;
            }
            data
        }
    };
    if data.is_empty() {
        return false;
    }
    contains_bytes(&data, pattern)
}

/// Substring search: scan for the pattern's last byte, then compare the window ending there.
fn contains_bytes(data: &[u8], pattern: &[u8]) -> bool {
    let Some(&last) = pattern.last() else { return true };
    let m = pattern.len();
    let mut i = m - 1;
    while i < data.len() {
        match data[i..].iter().position(|&b| b == last) {
            None => return false,
            Some(offset) => {
                let end = i + offset;
                if end + 1 >= m && &data[end + 1 - m..=end] == pattern {
                    return true;
                }
                i = end + 1;
            }
        }
    }
    false
}

// ---- refs ----------------------------------------------------------------------------------------------------

fn run_refs(ctx: &Context, params: &Map) -> Handled {
    let root = require_root(ctx)?;
    let target = params.get("target").map(py_str).unwrap_or_default();
    let guid = guid_of(&root, &target)?;
    let globs: Vec<String> = match params.get("in").filter(|v| v.truthy()) {
        Some(Value::List(items)) => items.iter().map(py_str).collect(),
        _ => REFERENCE_GLOBS.iter().map(|s| s.to_string()).collect(),
    };
    let found = files_containing(&format!("guid: {guid}"), &globs, &search_roots(&root), None)?;
    let prefix = format!("{}/", as_posix(&crate::project::resolve(&root)).trim_end_matches('/'));
    let paths: Vec<String> = found.into_iter().map(|p| p.strip_prefix(&prefix).map(str::to_string).unwrap_or(p)).collect();
    let text = limit_lines(paths.clone(), ctx.limit).join("\n");
    let data = Value::List(paths.into_iter().map(Value::Str).collect());
    Ok(CmdResult::ok(if text.is_empty() { "no references".into() } else { text }, data))
}

fn guid_of(root: &Path, target: &str) -> Result<String, UcliError> {
    let bare = target.strip_suffix('\n').unwrap_or(target);
    if bare.len() == 32 && bare.chars().all(|c| c.is_ascii_digit() || ('a'..='f').contains(&c)) {
        return Ok(target.to_string());
    }
    let meta = if target.ends_with(".meta") { target.to_string() } else { format!("{target}.meta") };
    for candidate in [root.join(&meta), PathBuf::from(&meta)] {
        if candidate.is_file() {
            return find_guid(&candidate);
        }
    }
    Err(UcliError::new(format!("no .meta file for '{target}' (give an asset path or a 32-digit guid)"), EXIT_FAILED))
}

// ---- loc (i2.py) -----------------------------------------------------------------------------------------------

struct Term {
    key: String,
    langs: Vec<(String, String)>,
}

fn indent(line: &str) -> usize {
    line.len() - line.trim_start_matches(' ').len()
}

fn index_of(lines: &[String], marker: &str) -> Option<usize> {
    lines.iter().position(|l| json::py_strip(l) == marker)
}

/// Physical lines with every quoted scalar that runs over several lines joined into one entry.
fn logical_lines(lines: Vec<String>) -> Vec<String> {
    let mut merged = Vec::new();
    let mut open: Vec<String> = Vec::new();
    for line in lines {
        if open.is_empty() && !(line.contains('"') || line.contains('\'')) {
            merged.push(line);
            continue;
        }
        open.push(line);
        let entry = open.join("\n");
        if !has_open_quote(&entry) {
            merged.push(entry);
            open.clear();
        }
    }
    if !open.is_empty() {
        merged.push(open.join("\n"));
    }
    merged
}

fn has_open_quote(entry: &str) -> bool {
    let first_line = entry.split('\n').next().unwrap_or("");
    let first = json::py_strip(first_line);
    let value = if let Some(rest) = first.strip_prefix("- ") { rest.trim_start_matches(json::py_isspace).to_string() } else { after_key(first) };
    let Some(quote) = value.chars().next().filter(|c| *c == '"' || *c == '\'') else { return false };
    let at = entry.find(value.as_str()).unwrap_or(0);
    !closes_quote(&entry[at..], quote)
}

fn after_key(line: &str) -> String {
    match line.split_once(": ") {
        Some((key, value)) if !key.is_empty() && key.replace('_', "").chars().all(char::is_alphanumeric) && !key.replace('_', "").is_empty() => {
            json::py_strip(value).to_string()
        }
        _ => String::new(),
    }
}

fn closes_quote(text: &str, quote: char) -> bool {
    let mut chars = text.chars().skip(1);
    if quote == '\'' {
        return chars.any(|c| c == '\'');
    }
    while let Some(c) = chars.next() {
        match c {
            '"' => return true,
            '\\' => {
                if chars.next().is_none() {
                    return false;
                }
            }
            _ => {}
        }
    }
    false
}

/// `^\s+Code:\s*(\S+)`
fn code_line(line: &str) -> Option<String> {
    let lead = line.chars().take_while(|c| json::py_isspace(*c)).count();
    if lead == 0 {
        return None;
    }
    let rest: String = line.chars().skip(lead).collect();
    let after = rest.strip_prefix("Code:")?;
    let value: String = after.trim_start_matches(json::py_isspace).chars().take_while(|c| !json::py_isspace(*c)).collect();
    (!value.is_empty()).then_some(value)
}

/// `^(\s*)- Term:\s?(.*)$` -> group 2.
fn term_line(line: &str) -> Option<String> {
    let rest = line.trim_start_matches(json::py_isspace);
    let after = rest.strip_prefix("- Term:")?;
    let after = match after.chars().next() {
        Some(c) if json::py_isspace(c) && c != '\n' => &after[c.len_utf8()..],
        _ => after,
    };
    let (value, tail) = match after.find('\n') {
        Some(nl) => (&after[..nl], &after[nl..]),
        None => (after, ""),
    };
    (tail.is_empty() || tail == "\n").then(|| value.to_string())
}

fn language_codes(lines: &[String]) -> Vec<String> {
    let Some(start) = index_of(lines, "mLanguages:") else { return Vec::new() };
    let base = indent(&lines[start]);
    let mut codes = Vec::new();
    for line in &lines[start + 1..] {
        if !json::py_strip(line).is_empty() && indent(line) <= base && !line.trim_start_matches(json::py_isspace).starts_with("- ") {
            break;
        }
        if let Some(code) = code_line(line) {
            codes.push(code);
        }
    }
    codes
}

fn fold(lines: &[String]) -> String {
    let mut text = String::new();
    let mut blank = 0;
    for line in lines {
        let piece = json::py_strip(line);
        if piece.is_empty() {
            blank += 1;
        } else if blank > 0 {
            text += &"\n".repeat(blank);
            text += piece;
            blank = 0;
        } else if text.ends_with('\\') && !text.ends_with("\\\\") {
            text.pop();
            text += piece;
        } else if text.is_empty() {
            text = piece.to_string();
        } else {
            text = format!("{text} {piece}");
        }
    }
    text
}

fn strip_quotes(text: &str, quote: char) -> String {
    let inner = &text[1..];
    inner.strip_suffix(quote).unwrap_or(inner).to_string()
}

fn unescape_double_quoted(text: &str) -> String {
    let chars: Vec<char> = text.chars().collect();
    let mut out = String::new();
    let mut i = 0;
    let hex = |from: usize, n: usize| -> Option<char> {
        if from + n > chars.len() {
            return None;
        }
        let s: String = chars[from..from + n].iter().collect();
        if !s.chars().all(|c| c.is_ascii_hexdigit()) {
            return None;
        }
        Some(char::from_u32(u32::from_str_radix(&s, 16).ok()?).unwrap_or('\u{fffd}'))
    };
    while i < chars.len() {
        if chars[i] != '\\' || i + 1 >= chars.len() {
            out.push(chars[i]);
            i += 1;
            continue;
        }
        let c = chars[i + 1];
        let width = match c {
            'x' => 2,
            'u' => 4,
            'U' => 8,
            _ => 0,
        };
        if width > 0 {
            if let Some(decoded) = hex(i + 2, width) {
                out.push(decoded);
                i += 2 + width;
                continue;
            }
        }
        out.push(match c {
            'n' => '\n',
            't' => '\t',
            'r' => '\r',
            '0' => '\0',
            'a' => '\u{7}',
            'b' => '\u{8}',
            'f' => '\u{c}',
            'v' => '\u{b}',
            'e' => '\u{1b}',
            'N' => '\u{85}',
            '_' => '\u{a0}',
            'L' => '\u{2028}',
            'P' => '\u{2029}',
            other => other,
        });
        i += 2;
    }
    out
}

fn decode_scalar(lines: &[String]) -> String {
    let text = fold(lines);
    if text.starts_with('"') {
        return unescape_double_quoted(&strip_quotes(&text, '"'));
    }
    if text.starts_with('\'') {
        return strip_quotes(&text, '\'').replace("''", "'");
    }
    text
}

fn language_values(lines: &[String]) -> Vec<String> {
    let Some(header) = lines.iter().position(|l| json::py_strip(l) == "Languages:") else { return Vec::new() };
    let base = indent(&lines[header]);
    let mut items: Vec<Vec<String>> = Vec::new();
    for line in &lines[header + 1..] {
        let stripped = line.trim_start_matches(json::py_isspace);
        if !json::py_strip(line).is_empty() && indent(line) <= base && !stripped.starts_with('-') {
            break;
        }
        if indent(line) == base && stripped.starts_with('-') {
            let first = stripped[1..].trim_start_matches(' ');
            items.push(first.split('\n').map(str::to_string).collect());
        } else if let Some(last) = items.last_mut() {
            last.extend(line.split('\n').map(str::to_string));
        }
    }
    items.iter().map(|item| decode_scalar(item)).collect()
}

fn iter_terms(path: &Path) -> Result<Vec<Term>, UcliError> {
    let bytes = std::fs::read(path).map_err(|e| crash("FileNotFoundError", crate::bridge::os_error_text(&e)))?;
    let bytes = bytes.strip_prefix(b"\xef\xbb\xbf").unwrap_or(&bytes);
    let text = String::from_utf8_lossy(bytes).replace("\r\n", "\n").replace('\r', "\n");
    let lines = logical_lines(py_splitlines(&text));
    let codes = language_codes(&lines);
    let Some(start) = index_of(&lines, "mTerms:") else { return Ok(Vec::new()) };
    let base = indent(&lines[start]);
    let mut terms = Vec::new();
    let mut entry: Vec<String> = Vec::new();
    let finish = |entry: &[String]| -> Term {
        let key = json::py_strip(&term_line(&entry[0]).unwrap_or_default()).to_string();
        let values = language_values(&entry[1..]);
        let langs = codes.iter().cloned().zip(values).filter(|(_, v)| !v.is_empty()).collect();
        Term { key, langs }
    };
    for line in &lines[start + 1..] {
        if !json::py_strip(line).is_empty() && indent(line) <= base && !line.trim_start_matches(json::py_isspace).starts_with("- ") {
            break;
        }
        if term_line(line).is_some() && !entry.is_empty() {
            terms.push(finish(&entry));
            entry.clear();
        }
        entry.push(line.clone());
    }
    if !entry.is_empty() {
        terms.push(finish(&entry));
    }
    Ok(terms)
}

fn run_loc(ctx: &Context, params: &Map) -> Handled {
    let query = params.get("query").filter(|q| q.truthy()).map(py_str);
    let needle = params.get("search").filter(|q| q.truthy()).map(py_str);
    if query.is_none() && needle.is_none() {
        return Err(usage_error("give a term key, a /regex/ over keys, or --search TEXT"));
    }
    let regex = match &query {
        Some(q) if q.chars().count() > 2 && q.starts_with('/') && q.ends_with('/') => {
            let inner = &q[1..q.len() - 1];
            Some(crate::regex::compile(inner).map_err(|e| usage_error(format!("invalid regex {q}: {e}")))?)
        }
        _ => None,
    };
    let key_matches = |key: &str| match (&query, &regex) {
        (None, _) => true,
        (_, Some(r)) => r.is_match(key),
        (Some(q), None) => key == q,
    };
    let root = require_root(ctx)?;
    let sources = files_containing("mTerms:", &["*.asset".to_string()], &search_roots(&root), Some(16384))?;
    if sources.is_empty() {
        return Err(UcliError::new("no I2 localization source found", EXIT_FAILED));
    }
    let mut terms = Vec::new();
    for source in &sources {
        terms.extend(iter_terms(Path::new(source))?);
    }
    let languages: Vec<String> = match params.get("lang").filter(|l| l.truthy()) {
        Some(Value::List(items)) => items.iter().map(py_str).collect(),
        _ => terms.iter().find(|t| !t.langs.is_empty()).map(|t| vec![t.langs[0].0.clone()]).unwrap_or_default(),
    };
    let mut lines = Vec::new();
    for term in terms.iter().filter(|t| key_matches(&t.key)) {
        let wanted: Vec<String> =
            if languages == ["all"] { term.langs.iter().map(|(c, _)| c.clone()).collect() } else { languages.clone() };
        for code in wanted {
            if let Some((_, text)) = term.langs.iter().find(|(c, _)| *c == code) {
                if needle.as_ref().map_or(true, |n| text.to_lowercase().contains(&n.to_lowercase())) {
                    lines.push(format!("{} | {code}: {}", term.key, text.replace('\n', "\\n")));
                }
            }
        }
    }
    if lines.is_empty() {
        return Ok(CmdResult::new(false, "no matching terms", Value::List(Vec::new()), EXIT_FAILED));
    }
    let text = limit_lines(lines.clone(), ctx.limit).join("\n");
    Ok(CmdResult::ok(text, Value::List(lines.into_iter().map(Value::Str).collect())))
}

// ---- elog (editorlog.py) ---------------------------------------------------------------------------------------------

fn default_log_path() -> PathBuf {
    let base = std::env::var_os("LOCALAPPDATA").filter(|v| !v.is_empty()).map(PathBuf::from)
        .unwrap_or_else(|| crate::discovery::home_dir().join("AppData").join("Local"));
    base.join("Unity").join("Editor").join("Editor.log")
}

fn decode_lines(data: &[u8]) -> Vec<String> {
    py_splitlines(&String::from_utf8_lossy(data))
}

fn read_tail(path: &Path, lines: i64) -> Vec<String> {
    use std::io::{Read, Seek, SeekFrom};
    let Ok(mut file) = std::fs::File::open(path) else { return Vec::new() };
    let Ok(mut position) = file.seek(SeekFrom::End(0)) else { return Vec::new() };
    let mut data: Vec<u8> = Vec::new();
    while position > 0 && (data.iter().filter(|b| **b == b'\n').count() as i64) <= lines {
        let step = position.min(1 << 16);
        position -= step;
        if file.seek(SeekFrom::Start(position)).is_err() {
            return Vec::new();
        }
        let mut block = vec![0u8; step as usize];
        if file.read_exact(&mut block).is_err() {
            return Vec::new();
        }
        block.extend_from_slice(&data);
        data = block;
    }
    if lines > 0 {
        crate::adb::py_tail(decode_lines(&data), lines)
    } else {
        Vec::new()
    }
}

fn read_from(path: &Path, offset: i64) -> (Vec<String>, i64) {
    let Ok(data) = std::fs::read(path) else { return (Vec::new(), offset) };
    let size = data.len() as i64;
    let start = if size < offset { 0 } else { offset.max(0) };
    let rest = &data[start as usize..];
    let complete = match rest.iter().rposition(|b| *b == b'\n') {
        Some(nl) => &rest[..nl + 1],
        None => &rest[..0],
    };
    (decode_lines(complete), start + complete.len() as i64)
}

fn file_size(path: &Path) -> i64 {
    std::fs::metadata(path).map(|m| m.len() as i64).unwrap_or(0)
}

fn read_new(path: &Path, cursor: &str, first_read_lines: i64) -> Result<Vec<String>, UcliError> {
    let saved = match crate::state::load_json(cursor) {
        Some(Value::Int(n)) => Some(n),
        Some(Value::Bool(b)) => Some(i64::from(b)),
        _ => None,
    };
    let Some(saved) = saved else {
        let tail = read_tail(path, first_read_lines);
        crate::state::save_json(cursor, &Value::Int(file_size(path)))?;
        return Ok(tail);
    };
    let (lines, offset) = read_from(path, saved);
    crate::state::save_json(cursor, &Value::Int(offset))?;
    Ok(lines)
}

fn is_error_line(line: &str) -> bool {
    if line.contains("Exception") || line.contains("Failed") || line.starts_with("Error") {
        return true;
    }
    let mut rest = line;
    while let Some(at) = rest.find("error CS") {
        let after = &rest[at + 8..];
        if after.chars().next().map_or(false, |c| c.is_ascii_digit()) {
            return true;
        }
        rest = &rest[at + 1..];
    }
    false
}

/// Lines matching the error pattern, each followed by the one line after it.
pub fn filter_errors(lines: &[String]) -> Vec<String> {
    let mut keep = vec![false; lines.len() + 1];
    for (i, line) in lines.iter().enumerate() {
        if is_error_line(line) {
            keep[i] = true;
            keep[i + 1] = true;
        }
    }
    lines.iter().enumerate().filter(|(i, _)| keep[*i]).map(|(_, l)| l.clone()).collect()
}

fn select_lines(path: &Path, only_new: bool, errors_only: bool, count: i64) -> Result<Vec<String>, UcliError> {
    let scan = if errors_only { 20000 } else { count };
    let lines = if only_new { read_new(path, "elog_cursor", scan)? } else { read_tail(path, scan) };
    let lines = if errors_only { filter_errors(&lines) } else { lines };
    Ok(crate::adb::py_tail(lines, count))
}

fn run_elog(ctx: &Context, params: &Map) -> Handled {
    let path = default_log_path();
    if !path.is_file() {
        return Err(UcliError::new(format!("no Editor log at {}", py_path(&path)), EXIT_FAILED));
    }
    let count = match params.get("lines").filter(|l| l.truthy()) {
        Some(v) => crate::output::int_of(v)?.as_i64().unwrap_or(50),
        None => 50,
    };
    let errors_only = params.get("errors").map(Value::truthy).unwrap_or(false);
    if params.get("follow").map(Value::truthy).unwrap_or(false) {
        for line in select_lines(&path, false, errors_only, count)? {
            crate::print_line(&line);
        }
        let mut offset = file_size(&path);
        let poll = testhook::seconds("UCLI_RS_FOLLOW_POLL_SECONDS", 0.5);
        let deadline = std::time::Instant::now() + std::time::Duration::from_secs_f64(ctx.timeout.max(0.0));
        while std::time::Instant::now() < deadline {
            std::thread::sleep(std::time::Duration::from_secs_f64(poll.max(0.0)));
            let (lines, next) = read_from(&path, offset);
            offset = next;
            for line in if errors_only { filter_errors(&lines) } else { lines } {
                crate::print_line(&line);
            }
        }
        return Ok(CmdResult::ok("", Value::Null));
    }
    let lines = select_lines(&path, params.get("new").map(Value::truthy).unwrap_or(false), errors_only, count)?;
    let text = lines.join("\n");
    Ok(CmdResult::ok(if text.is_empty() { "no matching lines".into() } else { text }, Value::List(lines.into_iter().map(Value::Str).collect())))
}

// ---- editors.py ------------------------------------------------------------------------------------------------------

fn hub_editor_dir() -> PathBuf {
    std::env::var_os("UCLI_RS_TEST_HUB_DIR").map(PathBuf::from).unwrap_or_else(|| PathBuf::from("C:/Program Files/Unity/Hub/Editor"))
}

/// Editor version -> its `Editor` folder; sorted by version like `sorted(installed.items())`.
pub fn installed_editors() -> Result<Vec<(String, PathBuf)>, UcliError> {
    let mut found: Vec<(String, PathBuf)> = Vec::new();
    if testhook::patched("editors.installed_editors") {
        if let Value::Dict(map) = testhook::call("editors.installed_editors", vec![])? {
            for (version, path) in map.iter() {
                found.push((version.clone(), PathBuf::from(py_str(path))));
            }
        }
    } else {
        let mut roots = vec![hub_editor_dir()];
        if let Some(appdata) = std::env::var_os("APPDATA").filter(|v| !v.is_empty()) {
            let file = PathBuf::from(appdata).join("UnityHub").join("secondaryInstallPath.json");
            if let Ok(text) = util::read_text(&file, true) {
                if let Ok(Value::Str(path)) = json::loads(&text) {
                    if !path.is_empty() {
                        roots.push(PathBuf::from(path));
                    }
                }
            }
        }
        for root in roots {
            let Ok(entries) = std::fs::read_dir(&root) else { continue };
            let mut folders: Vec<PathBuf> = entries.flatten().map(|e| e.path()).collect();
            folders.sort_by_key(|p| p.to_string_lossy().to_lowercase());
            for folder in folders {
                let name = folder.file_name().map(|n| n.to_string_lossy().into_owned()).unwrap_or_default();
                if folder.join("Editor").is_dir() && !found.iter().any(|(v, _)| *v == name) {
                    found.push((name, folder.join("Editor")));
                }
            }
        }
    }
    Ok(found)
}

/// `m_EditorVersion` from ProjectSettings/ProjectVersion.txt.
fn project_editor_version(root: &Path) -> Option<String> {
    let text = util::read_text(&root.join("ProjectSettings").join("ProjectVersion.txt"), true).ok()?;
    let mut start = 0;
    loop {
        if let Some(after) = text[start..].strip_prefix("m_EditorVersion:") {
            let value: String = after.trim_start_matches(json::py_isspace).chars().take_while(|c| !json::py_isspace(*c)).collect();
            if !value.is_empty() {
                return Some(value);
            }
        }
        start += text[start..].find('\n')? + 1;
    }
}

pub fn project_editor(root: &Path) -> Result<Option<PathBuf>, UcliError> {
    let Some(version) = project_editor_version(root) else { return Ok(None) };
    Ok(installed_editors()?.into_iter().find(|(v, _)| *v == version).map(|(_, p)| p))
}

fn project_editor_exe(root: &Path) -> Result<PathBuf, UcliError> {
    let Some(version) = project_editor_version(root) else {
        return Err(UcliError::new(
            format!("cannot read the Editor version of {} (ProjectSettings/ProjectVersion.txt)", py_path(root)),
            EXIT_FAILED,
        ));
    };
    match installed_editors()?.into_iter().find(|(v, _)| *v == version) {
        Some((_, editor)) => Ok(editor.join("Unity.exe")),
        None => Err(UcliError::new(format!("Unity {version} is not installed (see: ucli editors)"), EXIT_FAILED)),
    }
}

/// True while an Editor holds `Temp/UnityLockfile` (opening it for writing fails).
fn is_project_locked(root: &Path) -> bool {
    match std::fs::OpenOptions::new().read(true).write(true).open(root.join("Temp").join("UnityLockfile")) {
        Ok(_) => false,
        Err(e) => e.kind() != std::io::ErrorKind::NotFound,
    }
}

fn start_detached(command: Vec<String>) -> Result<(), UcliError> {
    if testhook::patched("editors.start_detached") {
        testhook::call("editors.start_detached", vec![Value::List(command.into_iter().map(Value::Str).collect())])?;
        return Ok(());
    }
    util::start_detached(&command).map_err(|e| {
        UcliError::new(format!("cannot start {}: {}", command[0], crate::bridge::os_error_text(&e)), EXIT_UNREACHABLE)
    })
}

fn run_unity(command: Vec<String>, timeout: f64) -> Result<i64, UcliError> {
    if testhook::patched("editors.run_unity") {
        let reply = testhook::call("editors.run_unity", vec![Value::List(command.into_iter().map(Value::Str).collect()), Value::Float(timeout)])?;
        return Ok(reply.as_i64().unwrap_or(0));
    }
    match util::run_process(&command, Some(timeout), false) {
        Ok(done) => Ok(done.code as i64),
        Err(util::ProcessError::Timeout) => Err(UcliError::new(format!("Unity batch run timed out after {}s", fmt_g(timeout)), EXIT_TIMEOUT)),
        Err(util::ProcessError::Os(e)) => {
            Err(UcliError::new(format!("cannot start Unity: {}", crate::bridge::os_error_text(&e)), EXIT_UNREACHABLE))
        }
    }
}

struct BatchResult {
    exit_code: i64,
    log: Vec<String>,
}

/// `Unity -batchmode -nographics [-quit] -projectPath <root> -logFile <temp> <args>`; refuses while an Editor has
/// the project open; returns the exit code and the log, then removes the temp log.
fn run_batch(root: &Path, args: &[String], timeout: f64, quit: bool) -> Result<BatchResult, UcliError> {
    if is_project_locked(root) {
        return Err(UcliError::new(
            "the project is open in an Editor (Temp/UnityLockfile is locked); use the bridge commands instead (status, \
             test run, build run, exec), or `ucli close` first",
            EXIT_FAILED,
        ));
    }
    let log_dir = util::mkdtemp("ucli-batch-").map_err(|e| crash("OSError", crate::bridge::os_error_text(&e)))?;
    let log_path = log_dir.join("unity.log");
    let mut command = vec![py_path(&project_editor_exe(root)?), "-batchmode".into(), "-nographics".into()];
    if quit {
        command.push("-quit".into());
    }
    command.extend(["-projectPath".into(), py_path(root), "-logFile".into(), py_path(&log_path)]);
    command.extend(args.iter().cloned());
    let outcome = run_unity(command, timeout.max(1800.0));
    let log = std::fs::read(&log_path).map(|d| decode_lines(&d)).unwrap_or_default();
    let _ = std::fs::remove_dir_all(&log_dir);
    Ok(BatchResult { exit_code: outcome?, log })
}

fn has_compile_error(log: &[String]) -> bool {
    log.iter().any(|line| {
        let mut rest = line.as_str();
        while let Some(at) = rest.find("error CS") {
            if rest[at + 8..].chars().next().map_or(false, |c| c.is_ascii_digit()) {
                return true;
            }
            rest = &rest[at + 1..];
        }
        false
    })
}

fn batch_exit_code(outcome: &BatchResult) -> i32 {
    if outcome.exit_code == 0 {
        0
    } else if has_compile_error(&outcome.log) {
        EXIT_COMPILE_ERRORS
    } else {
        EXIT_FAILED
    }
}

fn batch_report(outcome: BatchResult, label: &str, ctx: &Context, summary: Vec<String>) -> Handled {
    let mut lines = vec![format!("{label}: exit {}", outcome.exit_code)];
    lines.extend(summary);
    lines.extend(filter_errors(&outcome.log));
    let code = batch_exit_code(&outcome);
    let text = limit_lines(lines.clone(), ctx.limit).join("\n");
    Ok(CmdResult::new(outcome.exit_code == 0, text, Value::List(lines.into_iter().map(Value::Str).collect()), code))
}

fn passthrough(params: &Map) -> Vec<String> {
    match params.get("passthrough") {
        Some(Value::List(items)) => items.iter().map(py_str).collect(),
        _ => Vec::new(),
    }
}

fn run_batch_command(ctx: &Context, params: &Map) -> Handled {
    let args = passthrough(params);
    if args.is_empty() {
        return Err(usage_error("nothing to run: ucli run -- <unity arguments>"));
    }
    let root = require_root(ctx)?;
    batch_report(run_batch(&root, &args, ctx.timeout, true)?, "unity", ctx, Vec::new())
}

fn run_batch_tests(ctx: &Context, params: &Map) -> Handled {
    let root = require_root(ctx)?;
    let mode = params.get("mode").filter(|m| m.truthy()).map(py_str).unwrap_or_else(|| "EditMode".into());
    let folder = util::mkdtemp("ucli-tests-").map_err(|e| crash("OSError", crate::bridge::os_error_text(&e)))?;
    let xml_path = folder.join("results.xml");
    let result = (|| {
        let mut args = vec!["-runTests".to_string(), "-testPlatform".into(), mode.clone(), "-testResults".into(), py_path(&xml_path)];
        if let Some(Value::List(filters)) = params.get("filter").filter(|f| f.truthy()) {
            args.push("-testFilter".into());
            args.push(filters.iter().map(py_str).collect::<Vec<_>>().join(";"));
        }
        let outcome = run_batch(&root, &args, ctx.timeout, false)?;
        let size = std::fs::metadata(&xml_path).ok().filter(|m| m.is_file()).map(|m| m.len()).unwrap_or(0);
        if size == 0 {
            let code = match batch_exit_code(&outcome) {
                0 => EXIT_FAILED,
                c => c,
            };
            let mut error = UcliError::new(format!("unity exit {} and no test results were written", outcome.exit_code), code);
            error.details = filter_errors(&outcome.log).into_iter().take(5).collect();
            return Err(error);
        }
        summarize(&xml_path, &mode)
    })();
    let _ = std::fs::remove_dir_all(&folder);
    let data = result?;
    let failed = data.get("result").and_then(|r| r.get("summary")).and_then(|s| s.get("failed")).and_then(Value::as_i64).unwrap_or(0);
    let text = crate::output::format_result("test_summary", &data, ctx)?;
    Ok(CmdResult::new(failed == 0, text, data, if failed > 0 { crate::context::EXIT_TESTS_FAILED } else { 0 }))
}

/// nunit.summarize: NUnit 3 result XML -> the payload test_summary prints.
fn summarize(xml_path: &Path, label: &str) -> Result<Value, UcliError> {
    let fail = |m: String| UcliError::new(format!("cannot read test results {}: {m}", py_path(xml_path)), EXIT_FAILED);
    let bytes = std::fs::read(xml_path).map_err(|e| fail(crate::bridge::os_error_text(&e)))?;
    let root = crate::xml::parse(&String::from_utf8_lossy(&bytes)).map_err(fail)?;
    let mut cases = Vec::new();
    root.iter("test-case", &mut cases);
    let outcomes: Vec<(String, String, String)> = cases
        .iter()
        .map(|case| {
            let name = case.get("fullname").filter(|n| !n.is_empty()).or(case.get("name").filter(|n| !n.is_empty())).unwrap_or("?");
            let state = case.get("result").unwrap_or("").to_lowercase();
            let message = case.find("failure").and_then(|f| f.find("message")).map(|m| json::py_strip(&m.text).to_string()).unwrap_or_default();
            (name.to_string(), state, message)
        })
        .collect();
    let count = |states: &[&str]| outcomes.iter().filter(|o| states.contains(&o.1.as_str())).count() as i64;
    let duration = match root.get("duration").filter(|d| !d.is_empty()) {
        None => 0.0,
        Some(text) => crate::args::py_float(text).ok_or_else(|| crash("ValueError", format!("could not convert string to float: {}", json::repr_str(text))))?,
    };
    let mut summary = Map::new();
    summary.insert("passed".into(), Value::Int(count(&["passed"])));
    summary.insert("failed".into(), Value::Int(count(&["failed"])));
    summary.insert("skipped".into(), Value::Int(count(&["skipped", "ignored", "inconclusive"])));
    summary.insert("durationSeconds".into(), Value::Float(duration));
    let failures = outcomes
        .iter()
        .filter(|o| o.1 == "failed")
        .map(|(name, state, message)| {
            let mut m = Map::new();
            m.insert("fullName".into(), Value::Str(name.clone()));
            m.insert("state".into(), Value::Str(state.clone()));
            m.insert("message".into(), Value::Str(message.clone()));
            Value::Dict(m)
        })
        .collect();
    let mut result = Map::new();
    result.insert("summary".into(), Value::Dict(summary));
    result.insert("results".into(), Value::List(failures));
    let mut data = Map::new();
    data.insert("status".into(), Value::Str("succeeded".into()));
    data.insert("label".into(), Value::Str(label.into()));
    data.insert("result".into(), Value::Dict(result));
    Ok(Value::Dict(data))
}

fn run_batch_build(ctx: &Context, params: &Map) -> Handled {
    let method = params.get("method").map(py_str).unwrap_or_default();
    if !method.contains('.') {
        return Err(usage_error("--method needs Class.Method (a static method, namespace included)"));
    }
    let mut args = vec!["-executeMethod".to_string(), method.clone()];
    args.extend(passthrough(params));
    let root = require_root(ctx)?;
    let outcome = run_batch(&root, &args, ctx.timeout, true)?;
    let marks = ["Build completed with a result of", "Build Finished", "Total build time", "Total size", "Total errors", "Total warnings"];
    let summary = outcome.log.iter().filter(|l| marks.iter().any(|m| l.contains(m))).cloned().collect();
    batch_report(outcome, &format!("build {method}"), ctx, summary)
}

fn run_editors(ctx: &Context) -> Handled {
    let installed = installed_editors()?; // insertion order, like the dict: the Hub folder first, then the secondary one
    let mut sorted = installed.clone();
    sorted.sort_by(|a, b| a.0.cmp(&b.0));
    let wanted = ctx.project_root.as_deref().and_then(project_editor_version);
    let mut lines: Vec<String> = sorted
        .iter()
        .map(|(v, p)| format!("{} {v} {}", if Some(v) == wanted.as_ref() { "*" } else { " " }, as_posix(p)))
        .collect();
    if let Some(w) = &wanted {
        if !installed.iter().any(|(v, _)| v == w) {
            lines.push(format!("project needs {w} (not installed)"));
        }
    }
    let mut map = Map::new();
    for (v, p) in &installed {
        map.insert(v.clone(), Value::Str(as_posix(p)));
    }
    let mut data = Map::new();
    data.insert("installed".into(), Value::Dict(map));
    data.insert("project".into(), wanted.map(Value::Str).unwrap_or(Value::Null));
    let text = lines.join("\n");
    Ok(CmdResult::ok(if text.is_empty() { "no editors found".into() } else { text }, Value::Dict(data)))
}

fn run_open(ctx: &Context) -> Handled {
    let root = require_root(ctx)?;
    if is_project_locked(&root) {
        return Err(UcliError::new("the project is already open in an Editor (Temp/UnityLockfile is locked)", EXIT_FAILED));
    }
    let exe = project_editor_exe(&root)?;
    start_detached(vec![py_path(&exe), "-projectPath".into(), py_path(&root)])?;
    let version = exe.parent().and_then(Path::parent).and_then(Path::file_name).map(|n| n.to_string_lossy().into_owned()).unwrap_or_default();
    let name = root.file_name().map(|n| n.to_string_lossy().into_owned()).unwrap_or_default();
    Ok(CmdResult::ok(format!("started {version} for {name}"), Value::Null))
}

/// Asks the Editor to exit through the bridge, then waits for its port to go quiet.
fn run_close(session: &mut Session, ctx: &Context) -> Handled {
    let port = match session.bridge(ctx) {
        Ok(client) => client.port,
        Err(crate::context::Failure::Ucli(e)) => return Err(e),
        Err(crate::context::Failure::Peer(e)) => return Err(UcliError { kind: ErrKind::Peer, ..crate::runner::to_ucli_error(e) }),
    };
    if let Err(e) = crate::runner::request(session, ctx, "close", &Map::new()) {
        if e.exit_code == EXIT_FAILED {
            return Err(UcliError::new(format!("the Editor refused to exit: {}", e.message), EXIT_FAILED));
        }
    }
    let poll = testhook::seconds("UCLI_RS_CLOSE_POLL_SECONDS", 0.5);
    let deadline = std::time::Instant::now() + std::time::Duration::from_secs_f64(ctx.timeout.max(0.0));
    while crate::bridge::answers_ping(port) {
        if std::time::Instant::now() >= deadline {
            return Err(UcliError::new(
                format!("the Editor is still answering on port {port} after {}s", fmt_g(ctx.timeout)),
                EXIT_TIMEOUT,
            ));
        }
        std::thread::sleep(std::time::Duration::from_secs_f64(poll.max(0.0)));
    }
    Ok(CmdResult::ok("editor closed", Value::Null))
}

// ---- doctor ------------------------------------------------------------------------------------------------------

struct Check {
    status: &'static str,
    name: &'static str,
    detail: String,
}

fn check(status: &'static str, name: &'static str, detail: impl Into<String>) -> Check {
    Check { status, name, detail: detail.into() }
}

/// A check that raises is a FAIL line (`Type: message`) instead of aborting the report.
fn guarded(name: &'static str, result: Result<Check, UcliError>) -> Check {
    result.unwrap_or_else(|e| {
        let text = if e.kind == ErrKind::Crash { e.message } else { format!("UcliError: {}", e.message) };
        check("FAIL", name, text)
    })
}

fn run_doctor(session: &mut Session, ctx: &Context) -> Handled {
    let mut checks = Vec::new();
    match &ctx.project_root {
        None => checks.push(check("FAIL", "project", "not inside a Unity project (use --project)")),
        Some(root) => {
            checks.push(check("ok", "project", as_posix(root)));
            let hash = crate::project::project_hash(&crate::project::data_path(root));
            checks.push(check("ok", "hash", hash));
            checks.push(guarded("editor", (|| {
                let Some(version) = project_editor_version(root) else {
                    return Ok(check("FAIL", "editor", "ProjectSettings/ProjectVersion.txt unreadable"));
                };
                let installed = installed_editors()?.iter().any(|(v, _)| *v == version);
                Ok(check(
                    if installed { "ok" } else { "warn" },
                    "editor",
                    format!("project {version} {}", if installed { "installed" } else { "not installed" }),
                ))
            })()));
        }
    }
    if let Some(root) = &ctx.project_root {
        checks.extend(bridge_checks(root)?);
    }
    let port = crate::agent::agent_endpoint(ctx).map(|e| e.port).filter(|p| *p != 0);
    checks.push(match port {
        Some(p) => check("ok", "agent", format!("port={p}")),
        None => check("warn", "agent", "no agent port file (not in Play mode)"),
    });
    match crate::adb::find_adb(ctx.project_root.as_deref()) {
        Err(e) => {
            let text = if e.kind == ErrKind::Crash { e.message.split_once(": ").map(|(_, m)| m.to_string()).unwrap_or(e.message) } else { e.message };
            checks.push(check("warn", "adb", text))
        }
        Ok(path) => {
            session.adb.hint = ctx.project_root.clone();
            let devices = guarded("devices", session.adb.devices().map(|found| {
                let text = found.iter().map(crate::adb::describe).collect::<Vec<_>>().join(", ");
                check("ok", "devices", if text.is_empty() { "none".to_string() } else { text })
            }));
            checks.push(check("ok", "adb", as_posix(&path)));
            checks.push(devices);
        }
    }
    checks.push(match find_rg()? {
        Some(found) => check("ok", "rg", found),
        None => check("warn", "rg", "not found (refs and loc use the slower Python scan)"),
    });
    let failed = checks.iter().any(|c| c.status == "FAIL");
    let text = checks.iter().map(|c| format!("{} {}: {}", c.status, c.name, c.detail)).collect::<Vec<_>>().join("\n");
    let data = checks
        .iter()
        .map(|c| {
            let mut m = Map::new();
            m.insert("status".into(), Value::Str(c.status.into()));
            m.insert("name".into(), Value::Str(c.name.into()));
            m.insert("detail".into(), Value::Str(c.detail.clone()));
            Value::Dict(m)
        })
        .collect();
    Ok(CmdResult::new(!failed, text, Value::List(data), if failed { EXIT_FAILED } else { 0 }))
}

/// The bridge, in the order a failure would be diagnosed: switch, discovery file, Editor pid, status, ping, token.
fn bridge_checks(root: &Path) -> Result<Vec<Check>, UcliError> {
    use crate::discovery;
    let hash = crate::project::project_hash(&crate::project::data_path(root));
    if let Some(pid) = discovery::disabled_by(&hash) {
        return Ok(vec![check(
            "warn",
            "bridge-enabled",
            format!("off for this user (Editor pid {pid}); turn it on in Preferences > ucli > Editor bridge"),
        )]);
    }
    let dead_pid = discovery::recorded_pid(&hash).filter(|pid| !discovery::pid_alive(*pid));
    let found = discovery::read_discovery(&hash);
    if let Some(pid) = dead_pid {
        return Ok(vec![check("warn", "pid", format!("Editor pid {pid} is gone (stale discovery file removed)"))]);
    }
    let Some(found) = found else { return Ok(vec![check("warn", "bridge", "no discovery file (Editor closed?)")]) };
    let mut checks = vec![
        check("ok", "bridge-enabled", "on"),
        check("ok", "discovery", as_posix(&discovery::discovery_path(&hash))),
        check("ok", "pid", format!("{} alive", found.pid)),
        check(
            "ok",
            "status",
            format!("port={} unity={}{}", found.port, found.unity_version, if found.reloading { " reloading" } else { "" }),
        ),
    ];
    if found.reloading {
        checks.push(check("warn", "ping", "not checked while the Editor reloads"));
        checks.push(check("warn", "token", "not checked while the Editor reloads"));
    } else if !crate::bridge::answers_ping(found.port) {
        checks.push(check("warn", "ping", format!("port {} does not answer", found.port)));
        checks.push(check("warn", "token", "not checked (no ping)"));
    } else {
        let accepted = crate::bridge::token_accepted(found.port, &found.token)?;
        checks.push(check("ok", "ping", "answers"));
        checks.push(if accepted {
            check("ok", "token", "accepted")
        } else {
            check("FAIL", "token", "the bridge rejected the token in the discovery file (stale file? restart the Editor)")
        });
    }
    Ok(checks)
}
