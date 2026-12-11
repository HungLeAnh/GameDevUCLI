//! Per-command argument parsing: a faithful subset of Python 3.12's argparse (`parse_known_args` with
//! `allow_abbrev=False`, exactly the actions registry.build_parser adds), then registry.build_params.

use crate::context::{usage_error, UcliError};
use crate::json::{self, py_strip, repr_str, Map, Value};
use crate::registry::{Arg, Kind, Spec};
use std::collections::{HashMap, HashSet};

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum Nargs {
    One,      // nargs=None
    Optional, // nargs='?'
    Zero,     // store_true
}

struct Action<'a> {
    arg: &'a Arg,
    option_strings: Vec<String>,
    nargs: Nargs,
    append: bool,
    required: bool,
    dest: String,
}

impl Action<'_> {
    /// argparse's `_get_action_name`: the option strings joined by `/`, or a positional's metavar.
    fn display_name(&self) -> String {
        if self.option_strings.is_empty() {
            self.arg.name.clone()
        } else {
            self.option_strings.join("/")
        }
    }
    fn is_positional(&self) -> bool {
        self.option_strings.is_empty()
    }
}

fn arg_error(action: &Action, message: impl AsRef<str>) -> UcliError {
    usage_error(format!("argument {}: {}", action.display_name(), message.as_ref()))
}

fn build_actions(spec: &Spec) -> Vec<Action<'_>> {
    spec.args
        .iter()
        .map(|arg| match arg.kind {
            Kind::Pos => Action {
                arg,
                option_strings: Vec::new(),
                nargs: if arg.required { Nargs::One } else { Nargs::Optional },
                append: false,
                required: arg.required,
                dest: arg.dest(),
            },
            Kind::Flag | Kind::Opt => {
                let mut names = vec![format!("--{}", arg.name)];
                if let Some(short) = &arg.short {
                    names.push(format!("-{short}"));
                }
                let flag = arg.kind == Kind::Flag;
                Action {
                    arg,
                    option_strings: names,
                    nargs: if flag { Nargs::Zero } else { Nargs::One },
                    append: !flag && arg.type_ == "kv",
                    required: !flag && arg.required,
                    dest: arg.dest(),
                }
            }
        })
        .collect()
}

#[derive(Clone)]
struct OptionTuple {
    action: Option<usize>,
    option_string: String,
    sep: Option<String>,
    explicit_arg: Option<String>,
}

struct Parser<'a> {
    actions: Vec<Action<'a>>,
    option_map: HashMap<String, usize>,
}

pub struct Parsed {
    pub namespace: HashMap<String, Value>,
    pub extras: Vec<String>,
}

fn char_at(s: &str, i: usize) -> Option<char> {
    s.chars().nth(i)
}

fn is_negative_number(s: &str) -> bool {
    // ^-\d+$|^-\d*\.\d+$
    let Some(rest) = s.strip_prefix('-') else { return false };
    let digits = |t: &str| !t.is_empty() && t.chars().all(|c| c.is_ascii_digit());
    if digits(rest) {
        return true;
    }
    match rest.split_once('.') {
        Some((before, after)) => before.chars().all(|c| c.is_ascii_digit()) && digits(after),
        None => false,
    }
}

impl<'a> Parser<'a> {
    fn new(spec: &'a Spec) -> Self {
        let actions = build_actions(spec);
        let mut option_map = HashMap::new();
        for (i, action) in actions.iter().enumerate() {
            for name in &action.option_strings {
                option_map.insert(name.clone(), i);
            }
        }
        Parser { actions, option_map }
    }

    fn parse_optional(&self, arg: &str) -> Option<OptionTuple> {
        if arg.is_empty() || !arg.starts_with('-') {
            return None;
        }
        if let Some(&i) = self.option_map.get(arg) {
            return Some(OptionTuple { action: Some(i), option_string: arg.into(), sep: None, explicit_arg: None });
        }
        if arg.chars().count() == 1 {
            return None;
        }
        if let Some((option_string, explicit)) = arg.split_once('=') {
            if let Some(&i) = self.option_map.get(option_string) {
                return Some(OptionTuple {
                    action: Some(i),
                    option_string: option_string.into(),
                    sep: Some("=".into()),
                    explicit_arg: Some(explicit.into()),
                });
            }
        }
        if char_at(arg, 1) != Some('-') {
            // a single-dash option may carry its value: -fVALUE
            let prefix: String = arg.chars().take(2).collect();
            if let Some(&i) = self.option_map.get(&prefix) {
                let rest: String = arg.chars().skip(2).collect();
                return Some(OptionTuple {
                    action: Some(i),
                    option_string: prefix,
                    sep: Some(String::new()),
                    explicit_arg: Some(rest),
                });
            }
        }
        if is_negative_number(arg) {
            return None;
        }
        if arg.contains(' ') {
            return None;
        }
        Some(OptionTuple { action: None, option_string: arg.into(), sep: None, explicit_arg: None })
    }

    fn convert(&self, action: &Action, text: &str) -> Result<Value, UcliError> {
        let converted = match action.arg.type_.as_str() {
            "int" => py_int(text).ok_or("int"),
            "float" => py_float(text).map(Value::Float).ok_or("float"),
            "bool" => parse_bool(text).map(Value::Bool).ok_or("_parse_bool"),
            _ => Ok(Value::Str(text.to_string())),
        };
        converted.map_err(|type_name| arg_error(action, format!("invalid {type_name} value: {}", repr_str(text))))
    }

    fn get_values(&self, action: &Action, strings: &[String]) -> Result<Value, UcliError> {
        if strings.is_empty() && action.nargs == Nargs::Optional {
            return match &action.arg.default {
                Value::Str(s) => self.convert(action, s),
                other => Ok(other.clone()),
            };
        }
        if strings.len() == 1 && action.nargs != Nargs::Zero {
            return self.convert(action, &strings[0]);
        }
        let mut values = Vec::new();
        for s in strings {
            values.push(self.convert(action, s)?);
        }
        Ok(Value::List(values))
    }

    fn take_action(
        &self,
        index: usize,
        strings: &[String],
        ns: &mut HashMap<String, Value>,
        seen: &mut HashSet<usize>,
    ) -> Result<(), UcliError> {
        seen.insert(index);
        let action = &self.actions[index];
        let value = self.get_values(action, strings)?;
        if action.nargs == Nargs::Zero {
            ns.insert(action.dest.clone(), Value::Bool(true));
        } else if action.append {
            let mut items = match ns.get(&action.dest) {
                Some(Value::List(items)) => items.clone(),
                _ => Vec::new(),
            };
            items.push(value);
            ns.insert(action.dest.clone(), Value::List(items));
        } else {
            ns.insert(action.dest.clone(), value);
        }
        Ok(())
    }

    fn parse_known_args(&self, args: &[String]) -> Result<Parsed, UcliError> {
        let mut ns: HashMap<String, Value> = HashMap::new();
        for action in &self.actions {
            let default = if action.nargs == Nargs::Zero {
                Value::Bool(action.arg.default.truthy())
            } else {
                action.arg.default.clone()
            };
            ns.entry(action.dest.clone()).or_insert(default);
        }

        let mut option_indices: HashMap<usize, OptionTuple> = HashMap::new();
        let mut pattern: Vec<char> = Vec::with_capacity(args.len());
        let mut after_dashes = false;
        for (i, arg) in args.iter().enumerate() {
            if after_dashes {
                pattern.push('A');
            } else if arg == "--" {
                pattern.push('-');
                after_dashes = true;
            } else if let Some(tuple) = self.parse_optional(arg) {
                option_indices.insert(i, tuple);
                pattern.push('O');
            } else {
                pattern.push('A');
            }
        }

        let mut seen: HashSet<usize> = HashSet::new();
        let mut extras: Vec<String> = Vec::new();
        let mut positionals: Vec<usize> =
            (0..self.actions.len()).filter(|i| self.actions[*i].is_positional()).collect();

        let consume_positionals = |start: usize,
                                   positionals: &mut Vec<usize>,
                                   ns: &mut HashMap<String, Value>,
                                   seen: &mut HashSet<usize>|
         -> Result<usize, UcliError> {
            let nargs: Vec<Nargs> = positionals.iter().map(|i| self.actions[*i].nargs).collect();
            let counts = match_arguments_partial(&nargs, &pattern[start..]);
            let mut index = start;
            for (slot, count) in counts.iter().enumerate() {
                let mut taken: Vec<String> = args[index..index + count].to_vec();
                if pattern[index..index + count].contains(&'-') {
                    if let Some(at) = taken.iter().position(|s| s == "--") {
                        taken.remove(at);
                    }
                }
                index += count;
                self.take_action(positionals[slot], &taken, ns, seen)?;
            }
            positionals.drain(..counts.len());
            Ok(index)
        };

        let mut start = 0usize;
        let max_option = option_indices.keys().copied().max();
        while max_option.map_or(false, |max| start <= max) {
            let next_option = option_indices.keys().copied().filter(|i| *i >= start).min().unwrap();
            if start != next_option {
                let end = consume_positionals(start, &mut positionals, &mut ns, &mut seen)?;
                if end > start {
                    start = end;
                    continue;
                }
                start = end;
            }
            if !option_indices.contains_key(&start) {
                extras.extend_from_slice(&args[start..next_option]);
                start = next_option;
            }
            start = self.consume_optional(start, args, &pattern, &option_indices, &mut extras, &mut ns, &mut seen)?;
        }
        let stop = consume_positionals(start, &mut positionals, &mut ns, &mut seen)?;
        extras.extend_from_slice(&args[stop..]);

        let mut missing = Vec::new();
        for (i, action) in self.actions.iter().enumerate() {
            if seen.contains(&i) {
                continue;
            }
            if action.required {
                missing.push(action.display_name());
            } else if let Value::Str(default) = &action.arg.default {
                if ns.get(&action.dest) == Some(&action.arg.default) {
                    let converted = self.convert(action, default)?;
                    ns.insert(action.dest.clone(), converted);
                }
            }
        }
        if !missing.is_empty() {
            return Err(usage_error(format!("the following arguments are required: {}", missing.join(", "))));
        }
        Ok(Parsed { namespace: ns, extras })
    }

    #[allow(clippy::too_many_arguments)]
    fn consume_optional(
        &self,
        start: usize,
        args: &[String],
        pattern: &[char],
        option_indices: &HashMap<usize, OptionTuple>,
        extras: &mut Vec<String>,
        ns: &mut HashMap<String, Value>,
        seen: &mut HashSet<usize>,
    ) -> Result<usize, UcliError> {
        let tuple = option_indices[&start].clone();
        let mut action = tuple.action;
        let mut option_string = tuple.option_string;
        let mut sep = tuple.sep;
        let mut explicit_arg = tuple.explicit_arg;
        let mut action_tuples: Vec<(usize, Vec<String>)> = Vec::new();
        let stop;
        loop {
            let Some(index) = action else {
                extras.push(args[start].clone());
                return Ok(start + 1);
            };
            let current = &self.actions[index];
            if let Some(explicit) = explicit_arg.clone() {
                let arg_count = match_argument(current, &['A'])?;
                if arg_count == 0 && char_at(&option_string, 1) != Some('-') && !explicit.is_empty() {
                    if sep.as_deref().map_or(false, |s| !s.is_empty()) || explicit.starts_with('-') {
                        return Err(arg_error(current, format!("ignored explicit argument {}", repr_str(&explicit))));
                    }
                    action_tuples.push((index, Vec::new()));
                    let first = option_string.chars().next().unwrap();
                    let mut rest = explicit.chars();
                    let next_char = rest.next().unwrap();
                    option_string = format!("{first}{next_char}");
                    if let Some(&next_index) = self.option_map.get(&option_string) {
                        action = Some(next_index);
                        let remaining: String = rest.collect();
                        if remaining.is_empty() {
                            sep = None;
                            explicit_arg = None;
                        } else if let Some(after) = remaining.strip_prefix('=') {
                            sep = Some("=".into());
                            explicit_arg = Some(after.to_string());
                        } else {
                            sep = Some(String::new());
                            explicit_arg = Some(remaining);
                        }
                    } else {
                        extras.push(format!("{first}{explicit}"));
                        stop = start + 1;
                        break;
                    }
                } else if arg_count == 1 {
                    stop = start + 1;
                    action_tuples.push((index, vec![explicit]));
                    break;
                } else {
                    return Err(arg_error(current, format!("ignored explicit argument {}", repr_str(&explicit))));
                }
            } else {
                let begin = start + 1;
                let arg_count = match_argument(current, &pattern[begin..])?;
                stop = begin + arg_count;
                action_tuples.push((index, args[begin..stop].to_vec()));
                break;
            }
        }
        for (index, strings) in action_tuples {
            self.take_action(index, &strings, ns, seen)?;
        }
        Ok(stop)
    }
}

fn match_argument(action: &Action, pattern: &[char]) -> Result<usize, UcliError> {
    match action.nargs {
        Nargs::Zero => Ok(0),
        Nargs::One => {
            if pattern.first() == Some(&'A') {
                Ok(1)
            } else {
                Err(arg_error(action, "expected one argument"))
            }
        }
        Nargs::Optional => Ok(usize::from(pattern.first() == Some(&'A'))),
    }
}

/// argparse's `_match_arguments_partial` for positionals: `(-*A-*)` (nargs None) and `(-*A?-*)` (nargs '?'),
/// greedy with backtracking like `re.match`.
fn match_arguments_partial(nargs: &[Nargs], pattern: &[char]) -> Vec<usize> {
    for i in (1..=nargs.len()).rev() {
        let mut lengths = Vec::new();
        if match_groups(&nargs[..i], pattern, 0, &mut lengths) {
            let end: usize = lengths.iter().sum();
            if end < pattern.len() && pattern[end] == 'O' {
                while lengths.last() == Some(&0) {
                    lengths.pop();
                }
            }
            return lengths;
        }
    }
    Vec::new()
}

fn match_groups(nargs: &[Nargs], pattern: &[char], pos: usize, lengths: &mut Vec<usize>) -> bool {
    let Some((first, rest)) = nargs.split_first() else { return true };
    let dashes_from = |p: usize| pattern[p.min(pattern.len())..].iter().take_while(|c| **c == '-').count();
    let lead_max = dashes_from(pos);
    for lead in (0..=lead_max).rev() {
        let p1 = pos + lead;
        let has_a = pattern.get(p1) == Some(&'A');
        let a_options: &[usize] = match (first, has_a) {
            (Nargs::One, true) => &[1],
            (Nargs::One, false) => &[],
            (_, true) => &[1, 0],
            (_, false) => &[0],
        };
        for &a in a_options {
            let p2 = p1 + a;
            for trail in (0..=dashes_from(p2)).rev() {
                lengths.push(lead + a + trail);
                if match_groups(rest, pattern, p2 + trail, lengths) {
                    return true;
                }
                lengths.pop();
            }
        }
    }
    false
}

// ---- value conversion ---------------------------------------------------------------------------

/// Digits with single underscores between them (Python's numeric literal rule for int()/float()).
fn plain_digits(s: &str) -> Option<String> {
    if s.is_empty() || s.starts_with('_') || s.ends_with('_') || s.contains("__") {
        return None;
    }
    if !s.chars().all(|c| c.is_ascii_digit() || c == '_') {
        return None;
    }
    Some(s.replace('_', ""))
}

/// `int(text)`.
pub fn py_int(text: &str) -> Option<Value> {
    let s = py_strip(text);
    let (sign, body) = match s.chars().next() {
        Some('-') => ("-", &s[1..]),
        Some('+') => ("", &s[1..]),
        _ => ("", s),
    };
    let digits = plain_digits(body)?;
    Some(json::int_value(&format!("{sign}{digits}")))
}

/// `float(text)`.
pub fn py_float(text: &str) -> Option<f64> {
    let s = py_strip(text);
    let (negative, body) = match s.chars().next() {
        Some('-') => (true, &s[1..]),
        Some('+') => (false, &s[1..]),
        _ => (false, s),
    };
    let lower = body.to_ascii_lowercase();
    let special = match lower.as_str() {
        "inf" | "infinity" => Some(f64::INFINITY),
        "nan" => Some(f64::NAN),
        _ => None,
    };
    if let Some(value) = special {
        return Some(if negative { -value } else { value });
    }
    let (mantissa, exponent) = match lower.find('e') {
        Some(at) => (&lower[..at], Some(&lower[at + 1..])),
        None => (lower.as_str(), None),
    };
    let (int_part, frac_part) = match mantissa.split_once('.') {
        Some((i, f)) => (i, Some(f)),
        None => (mantissa, None),
    };
    let int_digits = if int_part.is_empty() { String::new() } else { plain_digits(int_part)? };
    let frac_digits = match frac_part {
        Some(f) if !f.is_empty() => plain_digits(f)?,
        _ => String::new(),
    };
    if int_digits.is_empty() && frac_digits.is_empty() {
        return None;
    }
    let mut normalized = format!("{}{}.{}", if negative { "-" } else { "" }, if int_digits.is_empty() { "0" } else { &int_digits }, if frac_digits.is_empty() { "0" } else { &frac_digits });
    if let Some(exp) = exponent {
        let (esign, edigits) = match exp.chars().next() {
            Some('-') => ("-", &exp[1..]),
            Some('+') => ("", &exp[1..]),
            _ => ("", exp),
        };
        normalized.push('e');
        normalized.push_str(esign);
        normalized.push_str(&plain_digits(edigits)?);
    }
    normalized.parse::<f64>().ok()
}

/// registry._parse_bool
pub fn parse_bool(text: &str) -> Option<bool> {
    match py_strip(text).to_lowercase().as_str() {
        "1" | "true" | "yes" | "on" => Some(true),
        "0" | "false" | "no" | "off" => Some(false),
        _ => None,
    }
}

// ---- registry.parse_params ----------------------------------------------------------------------

/// Parse the arguments after the command words into the parameter dict for the spec.
pub fn parse_params(spec: &Spec, rest: &[String]) -> Result<Map, UcliError> {
    if spec.raw_tail {
        let mut params = Map::new();
        params.insert("argv".into(), Value::List(rest.iter().cloned().map(Value::Str).collect()));
        return Ok(params);
    }
    let (rest, passthrough) = split_passthrough(spec, rest);
    let parser = Parser::new(spec);
    let parsed = parser.parse_known_args(&rest)?;
    let mut params = build_params(spec, &parser, &parsed)?;
    if spec.passthrough {
        params.insert("passthrough".into(), Value::List(passthrough.into_iter().map(Value::Str).collect()));
    }
    Ok(params)
}

fn split_passthrough(spec: &Spec, rest: &[String]) -> (Vec<String>, Vec<String>) {
    match rest.iter().position(|t| t == "--") {
        Some(cut) if spec.passthrough => (rest[..cut].to_vec(), rest[cut + 1..].to_vec()),
        _ => (rest.to_vec(), Vec::new()),
    }
}

fn build_params(spec: &Spec, parser: &Parser, parsed: &Parsed) -> Result<Map, UcliError> {
    let mut params = spec.fixed.clone();
    for (arg, action) in spec.args.iter().zip(parser.actions.iter()) {
        let value = parsed.namespace.get(&action.dest).cloned().unwrap_or(Value::Null);
        if value.is_null() || (arg.kind == Kind::Flag && value == Value::Bool(false)) {
            continue;
        }
        let decoded = decode(arg, value)?;
        set_nested(&mut params, arg.param_key(), decoded)?;
    }
    for token in &parsed.extras {
        let (key, value) = split_pair(token)?;
        set_nested(&mut params, &key, coerce_value(&value))?;
    }
    Ok(params)
}

/// JSON when valid ('3' -> 3, 'true' -> True, '[1]' -> [1]); otherwise the string itself.
pub fn coerce_value(text: &str) -> Value {
    json::loads(text).unwrap_or_else(|_| Value::Str(text.to_string()))
}

pub fn set_nested(target: &mut Map, dotted_key: &str, value: Value) -> Result<(), UcliError> {
    let parts: Vec<&str> = dotted_key.split('.').collect();
    let (leaf, parents) = parts.split_last().unwrap();
    let mut node = target;
    for part in parents {
        if !node.contains_key(part) {
            node.insert((*part).to_string(), Value::Dict(Map::new()));
        }
        match node.get_mut(part) {
            Some(Value::Dict(child)) => node = child,
            _ => {
                return Err(usage_error(format!(
                    "'{dotted_key}' conflicts with a non-object value at '{part}'"
                )))
            }
        }
    }
    node.insert((*leaf).to_string(), value);
    Ok(())
}

fn decode(arg: &Arg, value: Value) -> Result<Value, UcliError> {
    match arg.type_.as_str() {
        "csv" => {
            let text = json::py_str(&value);
            Ok(Value::List(
                text.split(',').map(py_strip).filter(|p| !p.is_empty()).map(|p| Value::Str(p.to_string())).collect(),
            ))
        }
        "kv" => {
            let tokens = match value {
                Value::List(items) => items,
                other => vec![other],
            };
            let mut pairs = Map::new();
            for token in tokens {
                let text = json::py_str(&token);
                let (key, raw) = split_pair(&text)
                    .map_err(|_| usage_error(format!("--{}: expected key=value, got '{}'", arg.name, text)))?;
                set_nested(&mut pairs, &key, coerce_value(&raw))?;
            }
            Ok(Value::Dict(pairs))
        }
        "json" => {
            let text = json::py_str(&value);
            json::loads(&text).map_err(|e| usage_error(format!("--{}: invalid JSON ({})", arg.name, e)))
        }
        _ => Ok(value),
    }
}

fn split_pair(token: &str) -> Result<(String, String), UcliError> {
    match token.split_once('=') {
        Some((key, value)) if !key.is_empty() && !key.starts_with('-') => Ok((key.to_string(), value.to_string())),
        _ => Err(usage_error(format!("unrecognized argument '{token}' (extra parameters are key=value)"))),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn python_numbers() {
        assert_eq!(py_int(" 1_000 "), Some(Value::Int(1000)));
        assert_eq!(py_int("1__0"), None);
        assert_eq!(py_float("2.5"), Some(2.5));
        assert_eq!(py_float(".5"), Some(0.5));
        assert_eq!(py_float("5."), Some(5.0));
        assert_eq!(py_float("."), None);
        assert_eq!(py_float("1e3"), Some(1000.0));
        assert_eq!(py_float("abc"), None);
    }

    #[test]
    fn optional_positional_is_not_consumed_before_an_option() {
        assert_eq!(match_arguments_partial(&[Nargs::Optional], &['O', 'A']), Vec::<usize>::new());
        assert_eq!(match_arguments_partial(&[Nargs::One, Nargs::Optional], &['A', 'A']), vec![1, 1]);
        assert_eq!(match_arguments_partial(&[Nargs::Optional], &[]), vec![0]);
    }
}
