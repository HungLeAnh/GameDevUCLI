//! `str(pathlib.Path)`: the separators and `.` parts pathlib normalizes away, so printed paths match Python.

use std::path::Path;

pub fn py_path(path: &Path) -> String {
    let text = path.to_string_lossy();
    if !cfg!(windows) {
        let mut parts: Vec<&str> = Vec::new();
        let absolute = text.starts_with('/');
        for part in text.split('/') {
            if !part.is_empty() && part != "." {
                parts.push(part);
            }
        }
        let body = parts.join("/");
        return if absolute { format!("/{body}") } else if body.is_empty() { ".".into() } else { body };
    }
    let text = text.replace('/', "\\");
    let (prefix, rest) = if let Some(rest) = text.strip_prefix("\\\\") {
        ("\\\\", rest.to_string())
    } else {
        ("", text.clone())
    };
    let leading = if prefix.is_empty() && rest.starts_with('\\') { "\\" } else { "" };
    let mut parts: Vec<&str> = Vec::new();
    for part in rest.split('\\') {
        if !part.is_empty() && part != "." {
            parts.push(part);
        }
    }
    let mut body = parts.join("\\");
    // a drive root keeps its separator: `C:\`
    if parts.len() == 1 && body.ends_with(':') && rest.len() > body.len() {
        body.push('\\');
    }
    let joined = format!("{prefix}{leading}{body}");
    if joined.is_empty() {
        ".".into()
    } else {
        joined
    }
}
