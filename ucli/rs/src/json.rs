//! JSON values with Python semantics: `json.loads` (C scanner, error messages included), `json.dumps` (default
//! separators, `ensure_ascii` on or off, float repr), and the `str()` / `repr()` / truthiness the Python CLI applies
//! to decoded values. Objects keep insertion order like a Python dict.

use std::fmt::Write as _;

#[derive(Clone, Debug, PartialEq)]
pub enum Value {
    Null,
    Bool(bool),
    Int(i64),
    /// An integer outside i64, kept as its decimal text (Python ints are unbounded).
    BigInt(String),
    Float(f64),
    Str(String),
    List(Vec<Value>),
    Dict(Map),
}

/// An insertion-ordered object; setting an existing key keeps its position (a Python dict).
#[derive(Clone, Debug, Default, PartialEq)]
pub struct Map {
    entries: Vec<(String, Value)>,
}

impl Map {
    pub fn new() -> Self {
        Map { entries: Vec::new() }
    }
    pub fn get(&self, key: &str) -> Option<&Value> {
        self.entries.iter().find(|(k, _)| k == key).map(|(_, v)| v)
    }
    pub fn get_mut(&mut self, key: &str) -> Option<&mut Value> {
        self.entries.iter_mut().find(|(k, _)| k == key).map(|(_, v)| v)
    }
    pub fn contains_key(&self, key: &str) -> bool {
        self.get(key).is_some()
    }
    pub fn insert(&mut self, key: String, value: Value) {
        match self.entries.iter_mut().find(|(k, _)| *k == key) {
            Some(slot) => slot.1 = value,
            None => self.entries.push((key, value)),
        }
    }
    pub fn remove(&mut self, key: &str) -> Option<Value> {
        let index = self.entries.iter().position(|(k, _)| k == key)?;
        Some(self.entries.remove(index).1)
    }
    pub fn iter(&self) -> impl Iterator<Item = (&String, &Value)> {
        self.entries.iter().map(|(k, v)| (k, v))
    }
    pub fn keys(&self) -> impl Iterator<Item = &String> {
        self.entries.iter().map(|(k, _)| k)
    }
    pub fn values(&self) -> impl Iterator<Item = &Value> {
        self.entries.iter().map(|(_, v)| v)
    }
    #[allow(dead_code)]
    pub fn len(&self) -> usize {
        self.entries.len()
    }
    pub fn is_empty(&self) -> bool {
        self.entries.is_empty()
    }
}

impl Value {
    pub fn get(&self, key: &str) -> Option<&Value> {
        match self {
            Value::Dict(map) => map.get(key),
            _ => None,
        }
    }
    pub fn as_str(&self) -> Option<&str> {
        match self {
            Value::Str(s) => Some(s),
            _ => None,
        }
    }
    pub fn as_dict(&self) -> Option<&Map> {
        match self {
            Value::Dict(m) => Some(m),
            _ => None,
        }
    }
    pub fn is_null(&self) -> bool {
        matches!(self, Value::Null)
    }
    /// Python truthiness.
    pub fn truthy(&self) -> bool {
        match self {
            Value::Null => false,
            Value::Bool(b) => *b,
            Value::Int(i) => *i != 0,
            Value::BigInt(_) => true,
            Value::Float(f) => *f != 0.0,
            Value::Str(s) => !s.is_empty(),
            Value::List(l) => !l.is_empty(),
            Value::Dict(m) => !m.is_empty(),
        }
    }
    /// `isinstance(v, int) and not isinstance(v, bool)`
    pub fn is_int(&self) -> bool {
        matches!(self, Value::Int(_) | Value::BigInt(_))
    }
    /// `isinstance(v, (int, float)) and not isinstance(v, bool)`
    pub fn is_number(&self) -> bool {
        matches!(self, Value::Int(_) | Value::BigInt(_) | Value::Float(_))
    }
    pub fn as_i64(&self) -> Option<i64> {
        match self {
            Value::Int(i) => Some(*i),
            _ => None,
        }
    }
    /// `float(v)` for a number (bool counts as 0/1 like Python).
    pub fn as_f64(&self) -> Option<f64> {
        match self {
            Value::Int(i) => Some(*i as f64),
            Value::BigInt(s) => s.parse::<f64>().ok(),
            Value::Float(f) => Some(*f),
            Value::Bool(b) => Some(if *b { 1.0 } else { 0.0 }),
            _ => None,
        }
    }
}

// ---- loads ---------------------------------------------------------------------------------------

/// `json.JSONDecodeError` text: `<msg>: line L column C (char P)`.
#[derive(Debug, Clone)]
pub struct DecodeError(pub String);

impl std::fmt::Display for DecodeError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str(&self.0)
    }
}

pub fn loads(text: &str) -> Result<Value, DecodeError> {
    let chars: Vec<char> = text.chars().collect();
    let parser = Parser { s: &chars };
    let start = parser.skip_ws(0);
    let (value, end) = match parser.scan_once(start) {
        Ok(found) => found,
        Err(Fail::Stop(at)) => return Err(parser.error("Expecting value", at)),
        Err(Fail::Error(e)) => return Err(e),
    };
    let end = parser.skip_ws(end);
    if end != chars.len() {
        return Err(parser.error("Extra data", end));
    }
    Ok(value)
}

enum Fail {
    Stop(usize),
    Error(DecodeError),
}

struct Parser<'a> {
    s: &'a [char],
}

fn is_json_ws(c: char) -> bool {
    matches!(c, ' ' | '\t' | '\n' | '\r')
}

impl<'a> Parser<'a> {
    fn skip_ws(&self, mut i: usize) -> usize {
        while i < self.s.len() && is_json_ws(self.s[i]) {
            i += 1;
        }
        i
    }

    fn error(&self, msg: &str, pos: usize) -> DecodeError {
        let before = &self.s[..pos.min(self.s.len())];
        let lineno = before.iter().filter(|c| **c == '\n').count() + 1;
        let colno = match before.iter().rposition(|c| *c == '\n') {
            Some(nl) => pos - nl,
            None => pos + 1,
        };
        DecodeError(format!("{msg}: line {lineno} column {colno} (char {pos})"))
    }

    fn starts_with(&self, i: usize, word: &str) -> bool {
        let mut j = i;
        for c in word.chars() {
            if j >= self.s.len() || self.s[j] != c {
                return false;
            }
            j += 1;
        }
        true
    }

    fn scan_once(&self, idx: usize) -> Result<(Value, usize), Fail> {
        if idx >= self.s.len() {
            return Err(Fail::Stop(idx));
        }
        match self.s[idx] {
            '"' => self.scan_string(idx + 1).map(|(s, end)| (Value::Str(s), end)).map_err(Fail::Error),
            '{' => self.parse_object(idx + 1),
            '[' => self.parse_array(idx + 1),
            'n' if self.starts_with(idx, "null") => Ok((Value::Null, idx + 4)),
            't' if self.starts_with(idx, "true") => Ok((Value::Bool(true), idx + 4)),
            'f' if self.starts_with(idx, "false") => Ok((Value::Bool(false), idx + 5)),
            'N' if self.starts_with(idx, "NaN") => Ok((Value::Float(f64::NAN), idx + 3)),
            'I' if self.starts_with(idx, "Infinity") => Ok((Value::Float(f64::INFINITY), idx + 8)),
            '-' if self.starts_with(idx, "-Infinity") => Ok((Value::Float(f64::NEG_INFINITY), idx + 9)),
            _ => self.match_number(idx),
        }
    }

    fn match_number(&self, start: usize) -> Result<(Value, usize), Fail> {
        let s = self.s;
        let n = s.len();
        let mut idx = start;
        if idx < n && s[idx] == '-' {
            idx += 1;
            if idx >= n {
                return Err(Fail::Stop(start));
            }
        }
        if idx < n && ('1'..='9').contains(&s[idx]) {
            idx += 1;
            while idx < n && s[idx].is_ascii_digit() {
                idx += 1;
            }
        } else if idx < n && s[idx] == '0' {
            idx += 1;
        } else {
            return Err(Fail::Stop(start));
        }
        let mut is_float = false;
        if idx + 1 < n && s[idx] == '.' && s[idx + 1].is_ascii_digit() {
            is_float = true;
            idx += 2;
            while idx < n && s[idx].is_ascii_digit() {
                idx += 1;
            }
        }
        if idx < n && (s[idx] == 'e' || s[idx] == 'E') {
            let e_start = idx;
            idx += 1;
            if idx < n && (s[idx] == '-' || s[idx] == '+') {
                idx += 1;
            }
            let digits_start = idx;
            while idx < n && s[idx].is_ascii_digit() {
                idx += 1;
            }
            if idx > digits_start {
                is_float = true;
            } else {
                idx = e_start;
            }
        }
        let text: String = s[start..idx].iter().collect();
        let value = if is_float {
            Value::Float(text.parse::<f64>().unwrap_or(f64::NAN))
        } else {
            int_value(&text)
        };
        Ok((value, idx))
    }

    fn scan_string(&self, end: usize) -> Result<(String, usize), DecodeError> {
        let s = self.s;
        let len = s.len();
        let begin = end - 1;
        let mut out = String::new();
        let mut end = end;
        loop {
            let mut next = end;
            let mut c = '\0';
            while next < len {
                c = s[next];
                if c == '"' || c == '\\' {
                    break;
                } else if (c as u32) <= 0x1f {
                    return Err(self.error("Invalid control character at", next));
                }
                next += 1;
            }
            if next >= len || !(c == '"' || c == '\\') {
                return Err(self.error("Unterminated string starting at", begin));
            }
            out.extend(&s[end..next]);
            next += 1;
            if c == '"' {
                end = next;
                break;
            }
            if next == len {
                return Err(self.error("Unterminated string starting at", begin));
            }
            let esc = s[next];
            if esc != 'u' {
                end = next + 1;
                let decoded = match esc {
                    '"' => '"',
                    '\\' => '\\',
                    '/' => '/',
                    'b' => '\u{8}',
                    'f' => '\u{c}',
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    _ => return Err(self.error("Invalid \\escape", end - 2)),
                };
                out.push(decoded);
            } else {
                next += 1;
                end = next + 4;
                if end >= len {
                    return Err(self.error("Invalid \\uXXXX escape", next - 1));
                }
                let mut code = match hex4(&s[next..end]) {
                    Some(v) => v,
                    None => return Err(self.error("Invalid \\uXXXX escape", end - 5)),
                };
                next = end;
                if (0xd800..=0xdbff).contains(&code)
                    && end + 6 < len
                    && s[next] == '\\'
                    && s[next + 1] == 'u'
                {
                    let low_start = next + 2;
                    let low_end = end + 6;
                    match hex4(&s[low_start..low_end]) {
                        Some(low) if (0xdc00..=0xdfff).contains(&low) => {
                            code = 0x10000 + ((code - 0xd800) << 10) + (low - 0xdc00);
                            end = low_end;
                        }
                        Some(_) => {}
                        None => return Err(self.error("Invalid \\uXXXX escape", low_end - 5)),
                    }
                }
                out.push(char::from_u32(code).unwrap_or('\u{fffd}'));
            }
        }
        Ok((out, end))
    }

    fn parse_object(&self, idx: usize) -> Result<(Value, usize), Fail> {
        let s = self.s;
        let n = s.len();
        let mut map = Map::new();
        let mut idx = self.skip_ws(idx);
        if idx >= n || s[idx] != '}' {
            loop {
                if idx >= n || s[idx] != '"' {
                    return Err(Fail::Error(
                        self.error("Expecting property name enclosed in double quotes", idx),
                    ));
                }
                let (key, next) = self.scan_string(idx + 1).map_err(Fail::Error)?;
                idx = self.skip_ws(next);
                if idx >= n || s[idx] != ':' {
                    return Err(Fail::Error(self.error("Expecting ':' delimiter", idx)));
                }
                idx = self.skip_ws(idx + 1);
                let (value, next) = self.scan_once(idx)?;
                map.insert(key, value);
                idx = self.skip_ws(next);
                if idx < n && s[idx] == '}' {
                    break;
                }
                if idx >= n || s[idx] != ',' {
                    return Err(Fail::Error(self.error("Expecting ',' delimiter", idx)));
                }
                idx = self.skip_ws(idx + 1);
            }
        }
        Ok((Value::Dict(map), idx + 1))
    }

    fn parse_array(&self, idx: usize) -> Result<(Value, usize), Fail> {
        let s = self.s;
        let n = s.len();
        let mut items = Vec::new();
        let mut idx = self.skip_ws(idx);
        if idx >= n || s[idx] != ']' {
            loop {
                let (value, next) = self.scan_once(idx)?;
                items.push(value);
                idx = self.skip_ws(next);
                if idx < n && s[idx] == ']' {
                    break;
                }
                if idx >= n || s[idx] != ',' {
                    return Err(Fail::Error(self.error("Expecting ',' delimiter", idx)));
                }
                idx = self.skip_ws(idx + 1);
            }
        }
        Ok((Value::List(items), idx + 1))
    }
}

fn hex4(chars: &[char]) -> Option<u32> {
    let mut value = 0u32;
    for c in chars {
        value = value * 16 + c.to_digit(16)?;
    }
    Some(value)
}

/// An integer from its decimal text: i64 when it fits, else kept as text.
pub fn int_value(text: &str) -> Value {
    match text.parse::<i64>() {
        Ok(i) => Value::Int(i),
        Err(_) => {
            let (negative, digits) = match text.strip_prefix('-') {
                Some(rest) => (true, rest),
                None => (false, text.strip_prefix('+').unwrap_or(text)),
            };
            let digits = digits.trim_start_matches('0');
            if digits.is_empty() {
                Value::Int(0)
            } else {
                Value::BigInt(format!("{}{}", if negative { "-" } else { "" }, digits))
            }
        }
    }
}

// ---- dumps ---------------------------------------------------------------------------------------

/// `json.dumps(value, ensure_ascii=...)` with the default separators `, ` and `: `.
pub fn dumps(value: &Value, ensure_ascii: bool) -> String {
    let mut out = String::new();
    dump_into(&mut out, value, ensure_ascii);
    out
}

fn dump_into(out: &mut String, value: &Value, ensure_ascii: bool) {
    match value {
        Value::Null => out.push_str("null"),
        Value::Bool(true) => out.push_str("true"),
        Value::Bool(false) => out.push_str("false"),
        Value::Int(i) => {
            let _ = write!(out, "{i}");
        }
        Value::BigInt(s) => out.push_str(s),
        Value::Float(f) => {
            if f.is_nan() {
                out.push_str("NaN");
            } else if f.is_infinite() {
                out.push_str(if *f > 0.0 { "Infinity" } else { "-Infinity" });
            } else {
                out.push_str(&float_repr(*f));
            }
        }
        Value::Str(s) => dump_str(out, s, ensure_ascii),
        Value::List(items) => {
            out.push('[');
            for (i, item) in items.iter().enumerate() {
                if i > 0 {
                    out.push_str(", ");
                }
                dump_into(out, item, ensure_ascii);
            }
            out.push(']');
        }
        Value::Dict(map) => {
            out.push('{');
            for (i, (k, v)) in map.iter().enumerate() {
                if i > 0 {
                    out.push_str(", ");
                }
                dump_str(out, k, ensure_ascii);
                out.push_str(": ");
                dump_into(out, v, ensure_ascii);
            }
            out.push('}');
        }
    }
}

pub fn dump_str(out: &mut String, s: &str, ensure_ascii: bool) {
    out.push('"');
    for c in s.chars() {
        match c {
            '"' => out.push_str("\\\""),
            '\\' => out.push_str("\\\\"),
            '\n' => out.push_str("\\n"),
            '\r' => out.push_str("\\r"),
            '\t' => out.push_str("\\t"),
            '\u{8}' => out.push_str("\\b"),
            '\u{c}' => out.push_str("\\f"),
            c if (c as u32) < 0x20 => {
                let _ = write!(out, "\\u{:04x}", c as u32);
            }
            c if ensure_ascii && (c as u32) > 0x7e => {
                let mut units = [0u16; 2];
                for unit in c.encode_utf16(&mut units) {
                    let _ = write!(out, "\\u{:04x}", unit);
                }
            }
            c => out.push(c),
        }
    }
    out.push('"');
}

// ---- Python str() / repr() -------------------------------------------------------------------------

/// `repr(float)`: the shortest round-trip digits, fixed notation for 1e-4 <= |x| < 1e16, else `1e+16` style.
pub fn float_repr(f: f64) -> String {
    if f.is_nan() {
        return "nan".into();
    }
    if f.is_infinite() {
        return if f > 0.0 { "inf".into() } else { "-inf".into() };
    }
    if f == 0.0 {
        return if f.is_sign_negative() { "-0.0".into() } else { "0.0".into() };
    }
    let sci = format!("{:e}", f); // e.g. "-1.5e-7", "1e16"
    let (mantissa, exp) = sci.split_once('e').unwrap();
    let exp: i32 = exp.parse().unwrap();
    let negative = mantissa.starts_with('-');
    let digits: String = mantissa.chars().filter(|c| c.is_ascii_digit()).collect();
    let sign = if negative { "-" } else { "" };
    if (-4..16).contains(&exp) {
        let point = exp + 1; // digits before the decimal point
        let body = if point <= 0 {
            format!("0.{}{}", "0".repeat((-point) as usize), digits)
        } else if (point as usize) >= digits.len() {
            format!("{}{}.0", digits, "0".repeat(point as usize - digits.len()))
        } else {
            format!("{}.{}", &digits[..point as usize], &digits[point as usize..])
        };
        format!("{sign}{body}")
    } else {
        let mant = if digits.len() > 1 { format!("{}.{}", &digits[..1], &digits[1..]) } else { digits.clone() };
        let esign = if exp < 0 { "-" } else { "+" };
        format!("{sign}{mant}e{esign}{:02}", exp.abs())
    }
}

/// `format(x, 'g')`: 6 significant digits, trailing zeros dropped.
pub fn fmt_g(x: f64) -> String {
    if x.is_nan() {
        return "nan".into();
    }
    if x.is_infinite() {
        return if x > 0.0 { "inf".into() } else { "-inf".into() };
    }
    if x == 0.0 {
        return if x.is_sign_negative() { "-0".into() } else { "0".into() };
    }
    let sci = format!("{:.5e}", x);
    let (mantissa, exp) = sci.split_once('e').unwrap();
    let exp: i32 = exp.parse().unwrap();
    if (-4..6).contains(&exp) {
        let decimals = (5 - exp).max(0) as usize;
        let fixed = format!("{:.*}", decimals, x);
        strip_zeros(&fixed)
    } else {
        let mant = strip_zeros(mantissa);
        let esign = if exp < 0 { "-" } else { "+" };
        format!("{mant}e{esign}{:02}", exp.abs())
    }
}

fn strip_zeros(text: &str) -> String {
    if text.contains('.') {
        text.trim_end_matches('0').trim_end_matches('.').to_string()
    } else {
        text.to_string()
    }
}

/// `str(value)` of a decoded JSON value.
pub fn py_str(value: &Value) -> String {
    match value {
        Value::Str(s) => s.clone(),
        other => py_repr(other),
    }
}

/// `repr(value)` of a decoded JSON value.
pub fn py_repr(value: &Value) -> String {
    match value {
        Value::Null => "None".into(),
        Value::Bool(true) => "True".into(),
        Value::Bool(false) => "False".into(),
        Value::Int(i) => i.to_string(),
        Value::BigInt(s) => s.clone(),
        Value::Float(f) => float_repr(*f),
        Value::Str(s) => repr_str(s),
        Value::List(items) => {
            let inner: Vec<String> = items.iter().map(py_repr).collect();
            format!("[{}]", inner.join(", "))
        }
        Value::Dict(map) => {
            let inner: Vec<String> = map.iter().map(|(k, v)| format!("{}: {}", repr_str(k), py_repr(v))).collect();
            format!("{{{}}}", inner.join(", "))
        }
    }
}

/// `repr(str)`: single quotes unless the text has a single quote and no double quote.
pub fn repr_str(s: &str) -> String {
    let quote = if s.contains('\'') && !s.contains('"') { '"' } else { '\'' };
    let mut out = String::with_capacity(s.len() + 2);
    out.push(quote);
    for c in s.chars() {
        let code = c as u32;
        if c == quote || c == '\\' {
            out.push('\\');
            out.push(c);
        } else if c == '\t' {
            out.push_str("\\t");
        } else if c == '\n' {
            out.push_str("\\n");
        } else if c == '\r' {
            out.push_str("\\r");
        } else if code < 0x20 || code == 0x7f {
            let _ = write!(out, "\\x{:02x}", code);
        } else if code < 0x7f {
            out.push(c);
        } else if is_printable(c) {
            out.push(c);
        } else if code <= 0xff {
            let _ = write!(out, "\\x{:02x}", code);
        } else if code <= 0xffff {
            let _ = write!(out, "\\u{:04x}", code);
        } else {
            let _ = write!(out, "\\U{:08x}", code);
        }
    }
    out.push(quote);
    out
}

/// An approximation of `str.isprintable` for non-ASCII characters: control, format, separator (other than the
/// ASCII space), surrogate and private-use characters are not printable.
fn is_printable(c: char) -> bool {
    let code = c as u32;
    !matches!(code,
        0x80..=0xa0 | 0xad | 0x600..=0x605 | 0x61c | 0x6dd | 0x70f | 0x1680 | 0x180e | 0x2000..=0x200f
        | 0x2028..=0x202f | 0x205f..=0x2064 | 0x2066..=0x206f | 0x3000 | 0xd800..=0xf8ff | 0xfeff
        | 0xfff9..=0xfffb | 0x110bd | 0x1d173..=0x1d17a | 0xe0001 | 0xe0020..=0xe007f | 0xf0000..=0x10ffff)
}

/// Python's `str.isspace` for one character.
pub fn py_isspace(c: char) -> bool {
    c.is_whitespace() || ('\u{1c}'..='\u{1f}').contains(&c)
}

pub fn py_strip(s: &str) -> &str {
    s.trim_matches(py_isspace)
}

/// `str.splitlines()`: splits on every Unicode line boundary, `\r\n` counting as one.
pub fn py_splitlines(s: &str) -> Vec<String> {
    let mut lines = Vec::new();
    let mut current = String::new();
    let mut chars = s.chars().peekable();
    while let Some(c) = chars.next() {
        match c {
            '\n' | '\u{b}' | '\u{c}' | '\u{1c}' | '\u{1d}' | '\u{1e}' | '\u{85}' | '\u{2028}' | '\u{2029}' => {
                lines.push(std::mem::take(&mut current));
            }
            '\r' => {
                if chars.peek() == Some(&'\n') {
                    chars.next();
                }
                lines.push(std::mem::take(&mut current));
            }
            c => current.push(c),
        }
    }
    if !current.is_empty() {
        lines.push(current);
    }
    lines
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn float_repr_matches_python() {
        assert_eq!(float_repr(2.5), "2.5");
        assert_eq!(float_repr(1.0), "1.0");
        assert_eq!(float_repr(100.0), "100.0");
        assert_eq!(float_repr(1e16), "1e+16");
        assert_eq!(float_repr(1.5e-7), "1.5e-07");
        assert_eq!(float_repr(0.0001), "0.0001");
        assert_eq!(float_repr(1e-5), "1e-05");
        assert_eq!(float_repr(1234567890123456.0), "1234567890123456.0");
        assert_eq!(float_repr(-0.1), "-0.1");
        assert_eq!(float_repr(0.1 + 0.2), "0.30000000000000004");
    }

    #[test]
    fn fmt_g_matches_python() {
        assert_eq!(fmt_g(60.0), "60");
        assert_eq!(fmt_g(0.15), "0.15");
        assert_eq!(fmt_g(2.0), "2");
        assert_eq!(fmt_g(1800.0), "1800");
        assert_eq!(fmt_g(1234567.0), "1.23457e+06");
        assert_eq!(fmt_g(0.00001), "1e-05");
        assert_eq!(fmt_g(62.0), "62");
    }

    #[test]
    fn loads_errors_match_python() {
        assert_eq!(loads("").unwrap_err().0, "Expecting value: line 1 column 1 (char 0)");
        assert_eq!(loads("{\"k\": 1").unwrap_err().0, "Expecting ',' delimiter: line 1 column 8 (char 7)");
        assert_eq!(loads("{k}").unwrap_err().0,
                   "Expecting property name enclosed in double quotes: line 1 column 2 (char 1)");
        assert_eq!(loads("01").unwrap_err().0, "Extra data: line 1 column 2 (char 1)");
        assert_eq!(loads("[1,").unwrap_err().0, "Expecting value: line 1 column 4 (char 3)");
    }

    #[test]
    fn dumps_matches_python() {
        let v = loads("{\"a\": [1, 2.0, \"\u{e9}\"], \"b\": null}").unwrap();
        assert_eq!(dumps(&v, true), "{\"a\": [1, 2.0, \"\\u00e9\"], \"b\": null}");
        assert_eq!(dumps(&v, false), "{\"a\": [1, 2.0, \"\u{e9}\"], \"b\": null}");
    }

    #[test]
    fn repr_matches_python() {
        assert_eq!(repr_str("a'b"), "\"a'b\"");
        assert_eq!(repr_str("C:\\x"), "'C:\\\\x'");
        assert_eq!(py_repr(&loads("{\"a\": [true, null]}").unwrap()), "{'a': [True, None]}");
    }
}
