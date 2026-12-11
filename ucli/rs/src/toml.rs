//! A port of Python's `tomllib` parser (3.12), so `.ucli/config.toml` reads the same and a broken one is reported
//! with the same message and position. Dates and times are parsed and validated but kept as `Value::Null`: the
//! project config only uses strings.

use crate::json::{repr_str, Map, Value};
use std::collections::{HashMap, HashSet};

type Key = Vec<String>;
type Res<T> = Result<T, String>;

const FROZEN: u8 = 0;
const EXPLICIT_NEST: u8 = 1;

fn is_ascii_ctrl(c: char) -> bool {
    (c as u32) < 32 || c as u32 == 127
}
fn illegal_basic(c: char) -> bool {
    is_ascii_ctrl(c) && c != '\t'
}
fn illegal_multiline(c: char) -> bool {
    is_ascii_ctrl(c) && c != '\t' && c != '\n'
}
fn is_ws(c: char) -> bool {
    c == ' ' || c == '\t'
}
fn is_ws_nl(c: char) -> bool {
    c == ' ' || c == '\t' || c == '\n'
}
fn is_bare(c: char) -> bool {
    c.is_ascii_alphanumeric() || c == '-' || c == '_'
}

fn key_repr(key: &[String]) -> String {
    let parts: Vec<String> = key.iter().map(|k| repr_str(k)).collect();
    if parts.len() == 1 {
        format!("({},)", parts[0])
    } else {
        format!("({})", parts.join(", "))
    }
}

#[derive(Default)]
struct FlagNode {
    flags: HashSet<u8>,
    recursive: HashSet<u8>,
    nested: HashMap<String, FlagNode>,
}

#[derive(Default)]
struct Flags {
    root: HashMap<String, FlagNode>,
    pending: Vec<(Key, u8)>,
}

impl Flags {
    fn add_pending(&mut self, key: Key, flag: u8) {
        if !self.pending.contains(&(key.clone(), flag)) {
            self.pending.push((key, flag));
        }
    }
    fn finalize_pending(&mut self) {
        for (key, flag) in std::mem::take(&mut self.pending) {
            self.set(&key, flag, false);
        }
    }
    fn unset_all(&mut self, key: &[String]) {
        let mut cont = &mut self.root;
        for k in &key[..key.len() - 1] {
            match cont.get_mut(k) {
                Some(node) => cont = &mut node.nested,
                None => return,
            }
        }
        cont.remove(&key[key.len() - 1]);
    }
    fn set(&mut self, key: &[String], flag: u8, recursive: bool) {
        let mut cont = &mut self.root;
        for k in &key[..key.len() - 1] {
            cont = &mut cont.entry(k.clone()).or_default().nested;
        }
        let node = cont.entry(key[key.len() - 1].clone()).or_default();
        if recursive {
            node.recursive.insert(flag);
        } else {
            node.flags.insert(flag);
        }
    }
    fn is(&self, key: &[String], flag: u8) -> bool {
        if key.is_empty() {
            return false;
        }
        let mut cont = &self.root;
        for k in &key[..key.len() - 1] {
            let Some(inner) = cont.get(k) else { return false };
            if inner.recursive.contains(&flag) {
                return true;
            }
            cont = &inner.nested;
        }
        match cont.get(&key[key.len() - 1]) {
            Some(node) => node.flags.contains(&flag) || node.recursive.contains(&flag),
            None => false,
        }
    }
}

/// NestedDict.get_or_create_nest
fn get_or_create_nest<'a>(root: &'a mut Map, key: &[String], access_lists: bool) -> Result<&'a mut Map, ()> {
    let mut cont: &mut Map = root;
    for k in key {
        if !cont.contains_key(k) {
            cont.insert(k.clone(), Value::Dict(Map::new()));
        }
        let mut value = cont.get_mut(k).unwrap();
        if access_lists {
            value = match value {
                Value::List(items) => items.last_mut().ok_or(())?,
                other => other,
            };
        }
        match value {
            Value::Dict(map) => cont = map,
            _ => return Err(()),
        }
    }
    Ok(cont)
}

fn append_nest_to_list(root: &mut Map, key: &[String]) -> Result<(), ()> {
    let cont = get_or_create_nest(root, &key[..key.len() - 1], true)?;
    let last = &key[key.len() - 1];
    match cont.get_mut(last) {
        Some(Value::List(items)) => items.push(Value::Dict(Map::new())),
        Some(_) => return Err(()),
        None => cont.insert(last.clone(), Value::List(vec![Value::Dict(Map::new())])),
    }
    Ok(())
}

struct Parser {
    s: Vec<char>,
}

impl Parser {
    fn at(&self, pos: usize) -> Option<char> {
        self.s.get(pos).copied()
    }
    fn starts_with(&self, pos: usize, text: &str) -> bool {
        let mut i = pos;
        for c in text.chars() {
            if self.at(i) != Some(c) {
                return false;
            }
            i += 1;
        }
        true
    }
    fn slice(&self, a: usize, b: usize) -> String {
        self.s[a.min(self.s.len())..b.min(self.s.len())].iter().collect()
    }
    fn err(&self, pos: usize, msg: &str) -> String {
        let coord = if pos >= self.s.len() {
            "end of document".to_string()
        } else {
            let before = &self.s[..pos];
            let line = before.iter().filter(|c| **c == '\n').count() + 1;
            let column = if line == 1 { pos + 1 } else { pos - before.iter().rposition(|c| *c == '\n').unwrap() };
            format!("line {line}, column {column}")
        };
        format!("{msg} (at {coord})")
    }
    fn skip(&self, mut pos: usize, pred: fn(char) -> bool) -> usize {
        while let Some(c) = self.at(pos) {
            if !pred(c) {
                break;
            }
            pos += 1;
        }
        pos
    }
    fn find(&self, pos: usize, expect: &str) -> Option<usize> {
        (pos..self.s.len()).find(|i| self.starts_with(*i, expect))
    }

    fn skip_until(&self, pos: usize, expect: &str, error_on: fn(char) -> bool, error_on_eof: bool) -> Res<usize> {
        let new_pos = match self.find(pos, expect) {
            Some(p) => p,
            None => {
                if error_on_eof {
                    return Err(self.err(self.s.len(), &format!("Expected {}", repr_str(expect))));
                }
                self.s.len()
            }
        };
        if let Some(bad) = (pos..new_pos).find(|i| error_on(self.s[*i])) {
            return Err(self.err(bad, &format!("Found invalid character {}", repr_str(&self.s[bad].to_string()))));
        }
        Ok(new_pos)
    }

    fn skip_comment(&self, pos: usize) -> Res<usize> {
        if self.at(pos) == Some('#') {
            return self.skip_until(pos + 1, "\n", illegal_basic, false);
        }
        Ok(pos)
    }

    fn skip_comments_and_array_ws(&self, mut pos: usize) -> Res<usize> {
        loop {
            let before = pos;
            pos = self.skip(pos, is_ws_nl);
            pos = self.skip_comment(pos)?;
            if pos == before {
                return Ok(pos);
            }
        }
    }

    fn parse_key_part(&self, pos: usize) -> Res<(usize, String)> {
        match self.at(pos) {
            Some(c) if is_bare(c) => {
                let end = self.skip(pos, is_bare);
                Ok((end, self.slice(pos, end)))
            }
            Some('\'') => self.parse_literal_str(pos),
            Some('"') => self.parse_basic_str(pos + 1, false),
            _ => Err(self.err(pos, "Invalid initial character for a key part")),
        }
    }

    fn parse_key(&self, pos: usize) -> Res<(usize, Key)> {
        let (mut pos, part) = self.parse_key_part(pos)?;
        let mut key = vec![part];
        pos = self.skip(pos, is_ws);
        while self.at(pos) == Some('.') {
            pos = self.skip(pos + 1, is_ws);
            let (next, part) = self.parse_key_part(pos)?;
            key.push(part);
            pos = self.skip(next, is_ws);
        }
        Ok((pos, key))
    }

    fn parse_key_value_pair(&self, pos: usize) -> Res<(usize, Key, Value)> {
        let (pos, key) = self.parse_key(pos)?;
        if self.at(pos) != Some('=') {
            return Err(self.err(pos, "Expected '=' after a key in a key/value pair"));
        }
        let pos = self.skip(pos + 1, is_ws);
        let (pos, value) = self.parse_value(pos)?;
        Ok((pos, key, value))
    }

    fn parse_literal_str(&self, pos: usize) -> Res<(usize, String)> {
        let start = pos + 1;
        let end = self.skip_until(start, "'", illegal_basic, true)?;
        Ok((end + 1, self.slice(start, end)))
    }

    fn parse_multiline_str(&self, pos: usize, literal: bool) -> Res<(usize, String)> {
        let mut pos = pos + 3;
        if self.at(pos) == Some('\n') {
            pos += 1;
        }
        let (delim, mut pos, mut result) = if literal {
            let end = self.skip_until(pos, "'''", illegal_multiline, true)?;
            ('\'', end + 3, self.slice(pos, end))
        } else {
            let (p, r) = self.parse_basic_str(pos, true)?;
            ('"', p, r)
        };
        for _ in 0..2 {
            if self.at(pos) != Some(delim) {
                return Ok((pos, result));
            }
            pos += 1;
            result.push(delim);
        }
        Ok((pos, result))
    }

    fn parse_basic_str(&self, pos: usize, multiline: bool) -> Res<(usize, String)> {
        let error_on: fn(char) -> bool = if multiline { illegal_multiline } else { illegal_basic };
        let mut result = String::new();
        let mut pos = pos;
        let mut start = pos;
        loop {
            let Some(c) = self.at(pos) else { return Err(self.err(pos, "Unterminated string")) };
            if c == '"' {
                if !multiline {
                    return Ok((pos + 1, result + &self.slice(start, pos)));
                }
                if self.starts_with(pos, "\"\"\"") {
                    return Ok((pos + 3, result + &self.slice(start, pos)));
                }
                pos += 1;
                continue;
            }
            if c == '\\' {
                result += &self.slice(start, pos);
                let (next, escaped) = self.parse_escape(pos, multiline)?;
                result += &escaped;
                pos = next;
                start = pos;
                continue;
            }
            if error_on(c) {
                return Err(self.err(pos, &format!("Illegal character {}", repr_str(&c.to_string()))));
            }
            pos += 1;
        }
    }

    fn parse_escape(&self, pos: usize, multiline: bool) -> Res<(usize, String)> {
        let id = self.slice(pos, pos + 2);
        let mut pos = pos + 2;
        if multiline && (id == "\\ " || id == "\\\t" || id == "\\\n") {
            if id != "\\\n" {
                pos = self.skip(pos, is_ws);
                match self.at(pos) {
                    None => return Ok((pos, String::new())),
                    Some('\n') => pos += 1,
                    Some(_) => return Err(self.err(pos, "Unescaped '\\' in a string")),
                }
            }
            return Ok((self.skip(pos, is_ws_nl), String::new()));
        }
        let simple = match id.as_str() {
            "\\b" => Some('\u{8}'),
            "\\t" => Some('\t'),
            "\\n" => Some('\n'),
            "\\f" => Some('\u{c}'),
            "\\r" => Some('\r'),
            "\\\"" => Some('"'),
            "\\\\" => Some('\\'),
            _ => None,
        };
        if let Some(c) = simple {
            return Ok((pos, c.to_string()));
        }
        let hex_len = match id.as_str() {
            "\\u" => 4,
            "\\U" => 8,
            _ => return Err(self.err(pos, "Unescaped '\\' in a string")),
        };
        let hex = self.slice(pos, pos + hex_len);
        if hex.chars().count() != hex_len || !hex.chars().all(|c| c.is_ascii_hexdigit()) {
            return Err(self.err(pos, "Invalid hex value"));
        }
        pos += hex_len;
        let code = u32::from_str_radix(&hex, 16).unwrap_or(u32::MAX);
        match char::from_u32(code) {
            Some(c) => Ok((pos, c.to_string())),
            None => Err(self.err(pos, "Escaped character is not a Unicode scalar value")),
        }
    }

    fn parse_array(&self, pos: usize) -> Res<(usize, Value)> {
        let mut pos = self.skip_comments_and_array_ws(pos + 1)?;
        let mut items = Vec::new();
        if self.at(pos) == Some(']') {
            return Ok((pos + 1, Value::List(items)));
        }
        loop {
            let (next, value) = self.parse_value(pos)?;
            items.push(value);
            pos = self.skip_comments_and_array_ws(next)?;
            match self.at(pos) {
                Some(']') => return Ok((pos + 1, Value::List(items))),
                Some(',') => {}
                _ => return Err(self.err(pos, "Unclosed array")),
            }
            pos = self.skip_comments_and_array_ws(pos + 1)?;
            if self.at(pos) == Some(']') {
                return Ok((pos + 1, Value::List(items)));
            }
        }
    }

    fn parse_inline_table(&self, pos: usize) -> Res<(usize, Value)> {
        let mut pos = self.skip(pos + 1, is_ws);
        let mut table = Map::new();
        let mut flags = Flags::default();
        if self.at(pos) == Some('}') {
            return Ok((pos + 1, Value::Dict(table)));
        }
        loop {
            let (next, key, value) = self.parse_key_value_pair(pos)?;
            pos = next;
            let (parent, stem) = key.split_at(key.len() - 1);
            if flags.is(&key, FROZEN) {
                return Err(self.err(pos, &format!("Cannot mutate immutable namespace {}", key_repr(&key))));
            }
            let nest = get_or_create_nest(&mut table, parent, false).map_err(|_| self.err(pos, "Cannot overwrite a value"))?;
            if nest.contains_key(&stem[0]) {
                return Err(self.err(pos, &format!("Duplicate inline table key {}", repr_str(&stem[0]))));
            }
            let container = matches!(value, Value::Dict(_) | Value::List(_));
            nest.insert(stem[0].clone(), value);
            pos = self.skip(pos, is_ws);
            match self.at(pos) {
                Some('}') => return Ok((pos + 1, Value::Dict(table))),
                Some(',') => {}
                _ => return Err(self.err(pos, "Unclosed inline table")),
            }
            if container {
                flags.set(&key, FROZEN, true);
            }
            pos = self.skip(pos + 1, is_ws);
        }
    }

    fn digits(&self, pos: usize, n: usize) -> Option<u32> {
        let text = self.slice(pos, pos + n);
        if text.chars().count() == n && text.chars().all(|c| c.is_ascii_digit()) {
            text.parse().ok()
        } else {
            None
        }
    }

    /// `HH:MM:SS(.fraction)?` with the ranges RE_LOCALTIME allows; returns the end.
    fn match_time(&self, pos: usize) -> Option<usize> {
        let h = self.digits(pos, 2)?;
        let m = self.digits(pos + 3, 2)?;
        let sec = self.digits(pos + 6, 2)?;
        if h > 23 || m > 59 || sec > 59 || self.at(pos + 2) != Some(':') || self.at(pos + 5) != Some(':') {
            return None;
        }
        let mut end = pos + 8;
        if self.at(end) == Some('.') && self.at(end + 1).map_or(false, |c| c.is_ascii_digit()) {
            end = self.skip(end + 1, |c| c.is_ascii_digit());
        }
        Some(end)
    }

    /// RE_DATETIME: a date, optionally followed by a time and an offset. Returns (end, year, month, day).
    fn match_datetime(&self, pos: usize) -> Option<(usize, u32, u32, u32)> {
        let year = self.digits(pos, 4)?;
        let month = self.digits(pos + 5, 2)?;
        let day = self.digits(pos + 8, 2)?;
        if self.at(pos + 4) != Some('-') || self.at(pos + 7) != Some('-') || !(1..=12).contains(&month) || !(1..=31).contains(&day) {
            return None;
        }
        let mut end = pos + 10;
        if matches!(self.at(end), Some('T' | 't' | ' ')) {
            if let Some(time_end) = self.match_time(end + 1) {
                end = time_end;
                match self.at(end) {
                    Some('Z' | 'z') => end += 1,
                    Some('+' | '-') => {
                        if let (Some(oh), Some(om)) = (self.digits(end + 1, 2), self.digits(end + 4, 2)) {
                            if oh <= 23 && om <= 59 && self.at(end + 3) == Some(':') {
                                end += 6;
                            }
                        }
                    }
                    _ => {}
                }
            }
        }
        Some((end, year, month, day))
    }

    /// RE_NUMBER; returns the end and the value.
    fn match_number(&self, pos: usize) -> Option<(usize, Value)> {
        let group = |mut p: usize, ok: fn(char) -> bool| -> Option<usize> {
            if !self.at(p).map_or(false, ok) {
                return None;
            }
            p += 1;
            loop {
                if self.at(p).map_or(false, ok) {
                    p += 1;
                } else if self.at(p) == Some('_') && self.at(p + 1).map_or(false, ok) {
                    p += 2;
                } else {
                    return Some(p);
                }
            }
        };
        if self.at(pos) == Some('0') {
            let radix: Option<(u32, fn(char) -> bool)> = match self.at(pos + 1) {
                Some('x') => Some((16, |c: char| c.is_ascii_hexdigit())),
                Some('b') => Some((2, |c: char| c == '0' || c == '1')),
                Some('o') => Some((8, |c: char| ('0'..='7').contains(&c))),
                _ => None,
            };
            if let Some((radix, ok)) = radix {
                if let Some(end) = group(pos + 2, ok) {
                    let digits = self.slice(pos + 2, end).replace('_', "");
                    let value = i64::from_str_radix(&digits, radix)
                        .map(Value::Int)
                        .unwrap_or_else(|_| Value::BigInt(digits));
                    return Some((end, value));
                }
            }
        }
        let mut p = pos;
        if matches!(self.at(p), Some('+' | '-')) {
            p += 1;
        }
        let int_end = match self.at(p) {
            Some('0') => p + 1,
            Some(c) if c.is_ascii_digit() => group(p, |c| c.is_ascii_digit())?,
            _ => return None,
        };
        let mut end = int_end;
        if self.at(end) == Some('.') {
            if let Some(frac_end) = group(end + 1, |c| c.is_ascii_digit()) {
                end = frac_end;
            }
        }
        if matches!(self.at(end), Some('e' | 'E')) {
            let mut e = end + 1;
            if matches!(self.at(e), Some('+' | '-')) {
                e += 1;
            }
            if let Some(exp_end) = group(e, |c| c.is_ascii_digit()) {
                end = exp_end;
            }
        }
        let text = self.slice(pos, end);
        if end > int_end {
            Some((end, Value::Float(crate::args::py_float(&text).unwrap_or(f64::NAN))))
        } else {
            Some((end, crate::args::py_int(&text).unwrap_or(Value::Int(0))))
        }
    }

    fn parse_value(&self, pos: usize) -> Res<(usize, Value)> {
        match self.at(pos) {
            Some('"') => {
                if self.starts_with(pos, "\"\"\"") {
                    return self.parse_multiline_str(pos, false).map(|(p, s)| (p, Value::Str(s)));
                }
                return self.parse_basic_str(pos + 1, false).map(|(p, s)| (p, Value::Str(s)));
            }
            Some('\'') => {
                if self.starts_with(pos, "'''") {
                    return self.parse_multiline_str(pos, true).map(|(p, s)| (p, Value::Str(s)));
                }
                return self.parse_literal_str(pos).map(|(p, s)| (p, Value::Str(s)));
            }
            Some('t') if self.starts_with(pos, "true") => return Ok((pos + 4, Value::Bool(true))),
            Some('f') if self.starts_with(pos, "false") => return Ok((pos + 5, Value::Bool(false))),
            Some('[') => return self.parse_array(pos),
            Some('{') => return self.parse_inline_table(pos),
            _ => {}
        }
        if let Some((end, year, month, day)) = self.match_datetime(pos) {
            let leap = (year % 4 == 0 && year % 100 != 0) || year % 400 == 0;
            let days = [31, if leap { 29 } else { 28 }, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31][month as usize - 1];
            if year == 0 || day > days {
                return Err(self.err(pos, "Invalid date or datetime"));
            }
            return Ok((end, Value::Null));
        }
        if let Some(end) = self.match_time(pos) {
            return Ok((end, Value::Null));
        }
        if let Some(found) = self.match_number(pos) {
            return Ok(found);
        }
        let three = self.slice(pos, pos + 3);
        if three == "inf" || three == "nan" {
            return Ok((pos + 3, Value::Float(crate::args::py_float(&three).unwrap())));
        }
        let four = self.slice(pos, pos + 4);
        if ["-inf", "+inf", "-nan", "+nan"].contains(&four.as_str()) {
            return Ok((pos + 4, Value::Float(crate::args::py_float(&four).unwrap())));
        }
        Err(self.err(pos, "Invalid value"))
    }
}

/// `tomllib.loads(text)`; the error is TOMLDecodeError's message.
pub fn loads(text: &str) -> Result<Map, String> {
    let p = Parser { s: text.replace("\r\n", "\n").chars().collect() };
    let mut data = Map::new();
    let mut flags = Flags::default();
    let mut header: Key = Vec::new();
    let mut pos = 0usize;
    loop {
        pos = p.skip(pos, is_ws);
        let Some(c) = p.at(pos) else { break };
        if c == '\n' {
            pos += 1;
            continue;
        }
        if is_bare(c) || c == '"' || c == '\'' {
            pos = key_value_rule(&p, pos, &mut data, &mut flags, &header)?;
            pos = p.skip(pos, is_ws);
        } else if c == '[' {
            flags.finalize_pending();
            let (next, key) = if p.at(pos + 1) == Some('[') {
                create_list_rule(&p, pos, &mut data, &mut flags)?
            } else {
                create_dict_rule(&p, pos, &mut data, &mut flags)?
            };
            header = key;
            pos = p.skip(next, is_ws);
        } else if c != '#' {
            return Err(p.err(pos, "Invalid statement"));
        }
        pos = p.skip_comment(pos)?;
        match p.at(pos) {
            None => break,
            Some('\n') => pos += 1,
            Some(_) => return Err(p.err(pos, "Expected newline or end of document after a statement")),
        }
    }
    Ok(data)
}

fn create_dict_rule(p: &Parser, pos: usize, data: &mut Map, flags: &mut Flags) -> Res<(usize, Key)> {
    let pos = p.skip(pos + 1, is_ws);
    let (pos, key) = p.parse_key(pos)?;
    if flags.is(&key, EXPLICIT_NEST) || flags.is(&key, FROZEN) {
        return Err(p.err(pos, &format!("Cannot declare {} twice", key_repr(&key))));
    }
    flags.set(&key, EXPLICIT_NEST, false);
    get_or_create_nest(data, &key, true).map_err(|_| p.err(pos, "Cannot overwrite a value"))?;
    if p.at(pos) != Some(']') {
        return Err(p.err(pos, "Expected ']' at the end of a table declaration"));
    }
    Ok((pos + 1, key))
}

fn create_list_rule(p: &Parser, pos: usize, data: &mut Map, flags: &mut Flags) -> Res<(usize, Key)> {
    let pos = p.skip(pos + 2, is_ws);
    let (pos, key) = p.parse_key(pos)?;
    if flags.is(&key, FROZEN) {
        return Err(p.err(pos, &format!("Cannot mutate immutable namespace {}", key_repr(&key))));
    }
    flags.unset_all(&key);
    flags.set(&key, EXPLICIT_NEST, false);
    append_nest_to_list(data, &key).map_err(|_| p.err(pos, "Cannot overwrite a value"))?;
    if !p.starts_with(pos, "]]") {
        return Err(p.err(pos, "Expected ']]' at the end of an array declaration"));
    }
    Ok((pos + 2, key))
}

fn key_value_rule(p: &Parser, pos: usize, data: &mut Map, flags: &mut Flags, header: &[String]) -> Res<usize> {
    let (pos, key, value) = p.parse_key_value_pair(pos)?;
    let (parent, stem) = key.split_at(key.len() - 1);
    let abs_parent: Key = header.iter().chain(parent.iter()).cloned().collect();
    for i in 1..key.len() {
        let cont_key: Key = header.iter().chain(key[..i].iter()).cloned().collect();
        if flags.is(&cont_key, EXPLICIT_NEST) {
            return Err(p.err(pos, &format!("Cannot redefine namespace {}", key_repr(&cont_key))));
        }
        flags.add_pending(cont_key, EXPLICIT_NEST);
    }
    if flags.is(&abs_parent, FROZEN) {
        return Err(p.err(pos, &format!("Cannot mutate immutable namespace {}", key_repr(&abs_parent))));
    }
    let nest = get_or_create_nest(data, &abs_parent, true).map_err(|_| p.err(pos, "Cannot overwrite a value"))?;
    if nest.contains_key(&stem[0]) {
        return Err(p.err(pos, "Cannot overwrite a value"));
    }
    let container = matches!(value, Value::Dict(_) | Value::List(_));
    nest.insert(stem[0].clone(), value);
    if container {
        let full: Key = header.iter().chain(key.iter()).cloned().collect();
        flags.set(&full, FROZEN, true);
    }
    Ok(pos)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn errors_match_tomllib() {
        assert_eq!(loads("[here.fields\n").unwrap_err(), "Expected ']' at the end of a table declaration (at line 1, column 13)");
        assert_eq!(loads("a = \n").unwrap_err(), "Invalid value (at line 1, column 5)");
        assert_eq!(loads("a = 1\na = 2\n").unwrap_err(), "Cannot overwrite a value (at line 2, column 6)");
        assert_eq!(loads("[a]\n[a]\n").unwrap_err(), "Cannot declare ('a',) twice (at line 2, column 3)");
        assert_eq!(loads("x\n").unwrap_err(), "Expected '=' after a key in a key/value pair (at line 1, column 2)");
        assert_eq!(loads("a = \"x\nb=1\n").unwrap_err(), "Illegal character '\\n' (at line 1, column 7)");
        assert_eq!(loads("a = 1 2\n").unwrap_err(), "Expected newline or end of document after a statement (at line 1, column 7)");
    }

    #[test]
    fn reads_tables_and_strings() {
        let data = loads("[here.fields]\ncoins = \"S:Wallet.coins\" # c\n[aliases]\nhome = 'click Btn'\nn = 0x1F\nd = 1979-05-27\n").unwrap();
        let here = data.get("here").unwrap().get("fields").unwrap();
        assert_eq!(here.get("coins"), Some(&Value::Str("S:Wallet.coins".into())));
        assert_eq!(data.get("aliases").unwrap().get("n"), Some(&Value::Int(31)));
    }
}
