//! A backtracking regex engine for the subset of Python `re` syntax users type into `loc /regex/` and
//! `dev log --grep`, with `re.error`'s messages for the common mistakes. `search` semantics (unanchored).
//!
//! Supported: literals, `.`, classes (`[a-z]`, `[^...]`, escapes inside), `\d \D \w \W \s \S \b \B \A \Z`,
//! `^ $`, groups `( )`, `(?: )`, `(?P<name> )`, `(?P=name)`, lookarounds `(?= ) (?! ) (?<= ) (?<! )`, inline flags
//! `(?i) (?m) (?s) (?x)` at the start, backreferences `\1`, quantifiers `* + ? {m} {m,} {,n} {m,n}` with lazy `?` and
//! possessive `+` forms.

#[derive(Debug, Clone)]
enum Node {
    Char(char),
    Any,
    Class(Vec<ClassItem>, bool),
    Start,
    End,
    StartAbs,
    EndAbs,
    WordB(bool),
    Group(Option<usize>, Box<Node>),
    Concat(Vec<Node>),
    Alt(Vec<Node>),
    Repeat(Box<Node>, usize, Option<usize>, Mode),
    Backref(usize),
    Look(Box<Node>, bool, bool), // node, behind, negated
}

#[derive(Debug, Clone, Copy, PartialEq)]
enum Mode {
    Greedy,
    Lazy,
    Possessive,
}

#[derive(Debug, Clone)]
enum ClassItem {
    Range(char, char),
    Digit(bool),
    Word(bool),
    Space(bool),
}

#[derive(Clone, Copy, Default)]
struct Flags {
    ignore_case: bool,
    multiline: bool,
    dotall: bool,
    verbose: bool,
}

pub struct Regex {
    node: Node,
    groups: usize,
    flags: Flags,
}

/// `re.error` text: `<message> at position N`.
#[derive(Debug)]
pub struct Error(pub String);

impl std::fmt::Display for Error {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str(&self.0)
    }
}

struct Parser {
    s: Vec<char>,
    i: usize,
    groups: usize,
    names: Vec<(String, usize)>,
    flags: Flags,
}

fn err(msg: impl Into<String>, pos: usize) -> Error {
    Error(format!("{} at position {pos}", msg.into()))
}

impl Parser {
    fn peek(&self) -> Option<char> {
        self.s.get(self.i).copied()
    }

    fn skip_verbose(&mut self) {
        if !self.flags.verbose {
            return;
        }
        loop {
            match self.peek() {
                Some(c) if c.is_whitespace() => self.i += 1,
                Some('#') => {
                    while let Some(c) = self.peek() {
                        self.i += 1;
                        if c == '\n' {
                            break;
                        }
                    }
                }
                _ => return,
            }
        }
    }

    fn parse_alt(&mut self) -> Result<Node, Error> {
        let mut branches = vec![self.parse_concat()?];
        while self.peek() == Some('|') {
            self.i += 1;
            branches.push(self.parse_concat()?);
        }
        Ok(if branches.len() == 1 { branches.pop().unwrap() } else { Node::Alt(branches) })
    }

    fn parse_concat(&mut self) -> Result<Node, Error> {
        let mut items: Vec<Node> = Vec::new();
        loop {
            self.skip_verbose();
            let Some(c) = self.peek() else { break };
            if c == '|' || c == ')' {
                break;
            }
            let start = self.i;
            let atom = self.parse_atom()?;
            let atom = self.parse_quantifier(atom, start)?;
            items.push(atom);
        }
        Ok(if items.len() == 1 { items.pop().unwrap() } else { Node::Concat(items) })
    }

    fn parse_quantifier(&mut self, atom: Node, _atom_start: usize) -> Result<Node, Error> {
        let mut node = atom;
        let mut quantified = false;
        loop {
            self.skip_verbose();
            let at = self.i;
            let (min, max) = match self.peek() {
                Some('*') => {
                    self.i += 1;
                    (0, None)
                }
                Some('+') => {
                    self.i += 1;
                    (1, None)
                }
                Some('?') => {
                    self.i += 1;
                    (0, Some(1))
                }
                Some('{') => match self.braces() {
                    Some((min, max, end)) => {
                        if let Some(max) = max {
                            if max < min {
                                return Err(err("min repeat greater than max repeat", at + 1));
                            }
                        }
                        self.i = end;
                        (min, max)
                    }
                    None => return Ok(node),
                },
                _ => return Ok(node),
            };
            if quantified {
                return Err(err("multiple repeat", at));
            }
            let mode = match self.peek() {
                Some('?') => {
                    self.i += 1;
                    Mode::Lazy
                }
                Some('+') => {
                    self.i += 1;
                    Mode::Possessive
                }
                _ => Mode::Greedy,
            };
            node = Node::Repeat(Box::new(node), min, max, mode);
            quantified = true;
        }
    }

    /// `{m}`, `{m,}`, `{,n}`, `{m,n}`; None when the brace is a literal.
    fn braces(&self) -> Option<(usize, Option<usize>, usize)> {
        let mut j = self.i + 1;
        let digits = |j: &mut usize| {
            let start = *j;
            while self.s.get(*j).map_or(false, |c| c.is_ascii_digit()) {
                *j += 1;
            }
            if *j > start {
                Some(self.s[start..*j].iter().collect::<String>().parse::<usize>().ok()?)
            } else {
                None
            }
        };
        let min = digits(&mut j);
        if self.s.get(j) == Some(&'}') {
            return min.map(|m| (m, Some(m), j + 1));
        }
        if self.s.get(j) != Some(&',') {
            return None;
        }
        j += 1;
        let max = digits(&mut j);
        if self.s.get(j) != Some(&'}') {
            return None;
        }
        Some((min.unwrap_or(0), max, j + 1))
    }

    fn parse_atom(&mut self) -> Result<Node, Error> {
        let start = self.i;
        let c = self.peek().unwrap();
        self.i += 1;
        match c {
            '.' => Ok(Node::Any),
            '^' => Ok(Node::Start),
            '$' => Ok(Node::End),
            '*' | '+' | '?' => Err(err("nothing to repeat", start)),
            '{' => {
                self.i = start;
                if self.braces().is_some() {
                    return Err(err("nothing to repeat", start));
                }
                self.i = start + 1;
                Ok(Node::Char('{'))
            }
            '[' => self.parse_class(start),
            '(' => self.parse_group(start),
            '\\' => self.parse_escape(start, false).map(|item| match item {
                Escaped::Node(n) => n,
                Escaped::Char(c) => Node::Char(c),
                Escaped::Class(item) => Node::Class(vec![item], false),
            }),
            c => Ok(Node::Char(c)),
        }
    }

    fn parse_group(&mut self, start: usize) -> Result<Node, Error> {
        let mut capture = true;
        let mut look: Option<(bool, bool)> = None;
        if self.peek() == Some('?') {
            self.i += 1;
            match self.peek() {
                Some(':') => {
                    self.i += 1;
                    capture = false;
                }
                Some('=') => {
                    self.i += 1;
                    look = Some((false, false));
                }
                Some('!') => {
                    self.i += 1;
                    look = Some((false, true));
                }
                Some('<') if matches!(self.s.get(self.i + 1), Some('=') | Some('!')) => {
                    let negated = self.s[self.i + 1] == '!';
                    self.i += 2;
                    look = Some((true, negated));
                }
                Some('P') => {
                    self.i += 1;
                    match self.peek() {
                        Some('<') => {
                            self.i += 1;
                            let name_start = self.i;
                            while self.peek().map_or(false, |c| c != '>') {
                                self.i += 1;
                            }
                            if self.peek() != Some('>') {
                                return Err(err("missing >, unterminated name", name_start));
                            }
                            let name: String = self.s[name_start..self.i].iter().collect();
                            if name.is_empty() {
                                return Err(err("missing group name", name_start));
                            }
                            if !(name.chars().next().unwrap().is_alphabetic() || name.starts_with('_'))
                                || !name.chars().all(|c| c.is_alphanumeric() || c == '_')
                            {
                                return Err(err(format!("bad character in group name '{name}'"), name_start));
                            }
                            self.i += 1;
                            self.names.push((name, self.groups + 1));
                        }
                        Some('=') => {
                            self.i += 1;
                            let name_start = self.i;
                            while self.peek().map_or(false, |c| c != ')') {
                                self.i += 1;
                            }
                            if self.peek() != Some(')') {
                                return Err(err("missing ), unterminated name", name_start));
                            }
                            let name: String = self.s[name_start..self.i].iter().collect();
                            self.i += 1;
                            return match self.names.iter().find(|(n, _)| *n == name) {
                                Some((_, index)) => Ok(Node::Backref(*index)),
                                None => Err(err(format!("unknown group name '{name}'"), name_start)),
                            };
                        }
                        _ => return Err(err("unknown extension ?P", start + 1)),
                    }
                }
                Some(c) if "imsx".contains(c) => {
                    let flags_start = self.i;
                    while let Some(c) = self.peek() {
                        match c {
                            'i' => self.flags.ignore_case = true,
                            'm' => self.flags.multiline = true,
                            's' => self.flags.dotall = true,
                            'x' => self.flags.verbose = true,
                            _ => break,
                        }
                        self.i += 1;
                    }
                    if self.peek() == Some(')') {
                        if flags_start != 2 {
                            return Err(err("global flags not at the start of the expression", start));
                        }
                        self.i += 1;
                        return Ok(Node::Concat(Vec::new()));
                    }
                    if self.peek() == Some(':') {
                        self.i += 1;
                        capture = false;
                    } else {
                        return Err(err("missing -, : or )", self.i));
                    }
                }
                Some(c) => return Err(err(format!("unknown extension ?{c}"), start + 1)),
                None => return Err(err("unexpected end of pattern", self.i)),
            }
        }
        let index = if capture && look.is_none() {
            self.groups += 1;
            Some(self.groups)
        } else {
            None
        };
        let inner = self.parse_alt()?;
        if self.peek() != Some(')') {
            return Err(err("missing ), unterminated subpattern", start));
        }
        self.i += 1;
        Ok(match look {
            Some((behind, negated)) => Node::Look(Box::new(inner), behind, negated),
            None => Node::Group(index, Box::new(inner)),
        })
    }

    fn parse_class(&mut self, start: usize) -> Result<Node, Error> {
        let mut items = Vec::new();
        let negated = if self.peek() == Some('^') {
            self.i += 1;
            true
        } else {
            false
        };
        let mut first = true;
        loop {
            let Some(c) = self.peek() else { return Err(err("unterminated character set", start)) };
            if c == ']' && !first {
                self.i += 1;
                break;
            }
            first = false;
            let item_start = self.i;
            self.i += 1;
            let low = if c == '\\' {
                match self.parse_escape(item_start, true)? {
                    Escaped::Char(c) => c,
                    Escaped::Class(item) => {
                        items.push(item);
                        continue;
                    }
                    Escaped::Node(_) => unreachable!(),
                }
            } else {
                c
            };
            if self.peek() == Some('-') && self.s.get(self.i + 1).map_or(false, |c| *c != ']') {
                self.i += 1;
                let high_start = self.i;
                let hc = self.peek().unwrap();
                self.i += 1;
                let high = if hc == '\\' {
                    match self.parse_escape(high_start, true)? {
                        Escaped::Char(c) => c,
                        _ => {
                            let text: String = self.s[item_start..self.i].iter().collect();
                            return Err(err(format!("bad character range {text}"), item_start));
                        }
                    }
                } else {
                    hc
                };
                if high < low {
                    let text: String = self.s[item_start..self.i].iter().collect();
                    return Err(err(format!("bad character range {text}"), item_start));
                }
                items.push(ClassItem::Range(low, high));
            } else {
                items.push(ClassItem::Range(low, low));
            }
        }
        Ok(Node::Class(items, negated))
    }

    fn parse_escape(&mut self, start: usize, in_class: bool) -> Result<Escaped, Error> {
        let Some(c) = self.peek() else { return Err(err("bad escape (end of pattern)", start)) };
        self.i += 1;
        let hex = |p: &mut Parser, n: usize, letter: char| -> Result<char, Error> {
            let text: String = p.s[p.i.min(p.s.len())..(p.i + n).min(p.s.len())].iter().collect();
            if text.chars().count() != n || !text.chars().all(|c| c.is_ascii_hexdigit()) {
                return Err(err(format!("incomplete escape \\{letter}{text}"), start));
            }
            p.i += n;
            char::from_u32(u32::from_str_radix(&text, 16).unwrap())
                .ok_or_else(|| err(format!("bad escape \\{letter}{text}"), start))
        };
        Ok(match c {
            'd' => Escaped::Class(ClassItem::Digit(false)),
            'D' => Escaped::Class(ClassItem::Digit(true)),
            'w' => Escaped::Class(ClassItem::Word(false)),
            'W' => Escaped::Class(ClassItem::Word(true)),
            's' => Escaped::Class(ClassItem::Space(false)),
            'S' => Escaped::Class(ClassItem::Space(true)),
            'n' => Escaped::Char('\n'),
            't' => Escaped::Char('\t'),
            'r' => Escaped::Char('\r'),
            'f' => Escaped::Char('\u{c}'),
            'v' => Escaped::Char('\u{b}'),
            'a' => Escaped::Char('\u{7}'),
            'x' => Escaped::Char(hex(self, 2, 'x')?),
            'u' => Escaped::Char(hex(self, 4, 'u')?),
            'U' => Escaped::Char(hex(self, 8, 'U')?),
            'b' if in_class => Escaped::Char('\u{8}'),
            'b' => Escaped::Node(Node::WordB(true)),
            'B' if !in_class => Escaped::Node(Node::WordB(false)),
            'A' if !in_class => Escaped::Node(Node::StartAbs),
            'Z' if !in_class => Escaped::Node(Node::EndAbs),
            '0' => {
                let mut value = 0u32;
                let mut n = 0;
                while n < 2 && self.peek().map_or(false, |c| ('0'..='7').contains(&c)) {
                    value = value * 8 + self.peek().unwrap().to_digit(8).unwrap();
                    self.i += 1;
                    n += 1;
                }
                Escaped::Char(char::from_u32(value).unwrap())
            }
            c if c.is_ascii_digit() => {
                let mut digits = c.to_string();
                if self.peek().map_or(false, |d| d.is_ascii_digit()) {
                    digits.push(self.peek().unwrap());
                    self.i += 1;
                }
                if in_class {
                    return Err(err(format!("bad escape \\{digits}"), start));
                }
                let index: usize = digits.parse().unwrap();
                if index > self.groups {
                    return Err(err(format!("invalid group reference {index}"), start + 1));
                }
                Escaped::Node(Node::Backref(index))
            }
            c if c.is_ascii_alphanumeric() => return Err(err(format!("bad escape \\{c}"), start)),
            c => Escaped::Char(c),
        })
    }
}

enum Escaped {
    Node(Node),
    Char(char),
    Class(ClassItem),
}

/// `re.compile(pattern)`.
pub fn compile(pattern: &str) -> Result<Regex, Error> {
    let mut p = Parser { s: pattern.chars().collect(), i: 0, groups: 0, names: Vec::new(), flags: Flags::default() };
    let node = p.parse_alt()?;
    if p.i < p.s.len() {
        return Err(err("unbalanced parenthesis", p.i));
    }
    Ok(Regex { node, groups: p.groups, flags: p.flags })
}

fn is_word(c: char) -> bool {
    c.is_alphanumeric() || c == '_'
}

fn fold(c: char) -> char {
    c.to_lowercase().next().unwrap_or(c)
}

struct Matcher<'a> {
    s: &'a [char],
    flags: Flags,
    steps: usize,
}

type Caps = Vec<Option<(usize, usize)>>;

impl Matcher<'_> {
    fn class_has(&self, items: &[ClassItem], c: char) -> bool {
        items.iter().any(|item| match item {
            ClassItem::Range(a, b) => {
                (*a <= c && c <= *b)
                    || (self.flags.ignore_case && {
                        let f = fold(c);
                        let u = c.to_uppercase().next().unwrap_or(c);
                        (*a <= f && f <= *b) || (*a <= u && u <= *b)
                    })
            }
            ClassItem::Digit(neg) => (c.is_ascii_digit() || (!c.is_ascii() && c.is_numeric())) != *neg,
            ClassItem::Word(neg) => is_word(c) != *neg,
            ClassItem::Space(neg) => crate::json::py_isspace(c) != *neg,
        })
    }

    /// Match `nodes[0..]` at `pos`, then call `k`. Returns true when the whole continuation succeeded.
    fn m(&mut self, nodes: &[&Node], pos: usize, caps: &mut Caps, k: &mut dyn FnMut(&mut Self, usize, &mut Caps) -> bool) -> bool {
        self.steps += 1;
        if self.steps > 5_000_000 {
            return false;
        }
        let Some((first, rest)) = nodes.split_first() else { return k(self, pos, caps) };
        let s = self.s;
        match first {
            Node::Char(c) => {
                let ok = pos < s.len() && (s[pos] == *c || (self.flags.ignore_case && fold(s[pos]) == fold(*c)));
                ok && self.m(rest, pos + 1, caps, k)
            }
            Node::Any => pos < s.len() && (self.flags.dotall || s[pos] != '\n') && self.m(rest, pos + 1, caps, k),
            Node::Class(items, negated) => {
                pos < s.len() && self.class_has(items, s[pos]) != *negated && self.m(rest, pos + 1, caps, k)
            }
            Node::Start => {
                let ok = pos == 0 || (self.flags.multiline && s[pos - 1] == '\n');
                ok && self.m(rest, pos, caps, k)
            }
            Node::End => {
                let ok = pos == s.len()
                    || (pos + 1 == s.len() && s[pos] == '\n')
                    || (self.flags.multiline && s[pos] == '\n');
                ok && self.m(rest, pos, caps, k)
            }
            Node::StartAbs => pos == 0 && self.m(rest, pos, caps, k),
            Node::EndAbs => pos == s.len() && self.m(rest, pos, caps, k),
            Node::WordB(want) => {
                let before = pos > 0 && is_word(s[pos - 1]);
                let after = pos < s.len() && is_word(s[pos]);
                ((before != after) == *want) && self.m(rest, pos, caps, k)
            }
            Node::Concat(items) => {
                let mut all: Vec<&Node> = items.iter().collect();
                all.extend_from_slice(rest);
                self.m(&all, pos, caps, k)
            }
            Node::Alt(branches) => {
                for branch in branches {
                    let mut all: Vec<&Node> = vec![branch];
                    all.extend_from_slice(rest);
                    let saved = caps.clone();
                    if self.m(&all, pos, caps, k) {
                        return true;
                    }
                    *caps = saved;
                }
                false
            }
            Node::Group(index, inner) => {
                let rest: Vec<&Node> = rest.to_vec();
                match index {
                    None => {
                        let mut all: Vec<&Node> = vec![inner];
                        all.extend_from_slice(&rest);
                        self.m(&all, pos, caps, k)
                    }
                    Some(index) => {
                        let index = *index;
                        let start = pos;
                        let mut cont = |me: &mut Self, end: usize, caps: &mut Caps| {
                            let old = caps[index];
                            caps[index] = Some((start, end));
                            if me.m(&rest, end, caps, k) {
                                return true;
                            }
                            caps[index] = old;
                            false
                        };
                        self.m(&[inner], pos, caps, &mut cont)
                    }
                }
            }
            Node::Backref(index) => match caps.get(*index).copied().flatten() {
                Some((a, b)) => {
                    let len = b - a;
                    let ok = pos + len <= s.len()
                        && (0..len).all(|i| {
                            s[a + i] == s[pos + i] || (self.flags.ignore_case && fold(s[a + i]) == fold(s[pos + i]))
                        });
                    ok && self.m(rest, pos + len, caps, k)
                }
                None => false,
            },
            Node::Look(inner, behind, negated) => {
                let found = if *behind {
                    (0..=pos).rev().any(|start| {
                        let mut probe = caps.clone();
                        self.m(&[inner], start, &mut probe, &mut |_, end, _| end == pos)
                    })
                } else {
                    let mut probe = caps.clone();
                    self.m(&[inner], pos, &mut probe, &mut |_, _, _| true)
                };
                found != *negated && self.m(rest, pos, caps, k)
            }
            Node::Repeat(inner, min, max, mode) => {
                let rest: Vec<&Node> = rest.to_vec();
                self.repeat(inner, *min, *max, *mode, 0, pos, usize::MAX, &rest, caps, k)
            }
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn repeat(
        &mut self,
        inner: &Node,
        min: usize,
        max: Option<usize>,
        mode: Mode,
        count: usize,
        pos: usize,
        last: usize,
        rest: &[&Node],
        caps: &mut Caps,
        k: &mut dyn FnMut(&mut Self, usize, &mut Caps) -> bool,
    ) -> bool {
        if mode == Mode::Possessive {
            // match greedily as far as possible, never give back
            let mut at = pos;
            let mut n = 0;
            while max.map_or(true, |m| n < m) {
                let mut end = None;
                let mut probe = caps.clone();
                if self.m(&[inner], at, &mut probe, &mut |_, e, _| {
                    end = Some(e);
                    true
                }) {
                    let e = end.unwrap();
                    *caps = probe;
                    if e == at {
                        n = n.max(min);
                        break;
                    }
                    at = e;
                    n += 1;
                } else {
                    break;
                }
            }
            return n >= min && self.m(rest, at, caps, k);
        }
        let can_more = max.map_or(true, |m| count < m) && pos != last;
        let try_more = |me: &mut Self, caps: &mut Caps, k: &mut dyn FnMut(&mut Self, usize, &mut Caps) -> bool| {
            if !can_more {
                return false;
            }
            let rest = rest;
            let mut cont = |me: &mut Self, end: usize, caps: &mut Caps| {
                if end == pos && count >= min {
                    return false; // an empty iteration past the minimum would loop forever
                }
                me.repeat(inner, min, max, mode, count + 1, end, pos, rest, caps, k)
            };
            me.m(&[inner], pos, caps, &mut cont)
        };
        if count < min {
            return try_more(self, caps, k);
        }
        if mode == Mode::Greedy {
            let saved = caps.clone();
            if try_more(self, caps, k) {
                return true;
            }
            *caps = saved;
            self.m(rest, pos, caps, k)
        } else {
            let saved = caps.clone();
            if self.m(rest, pos, caps, k) {
                return true;
            }
            *caps = saved;
            try_more(self, caps, k)
        }
    }
}

impl Regex {
    /// The groups of the first match (group 0 = the whole match), as char ranges; `anchored` = `re.match`.
    pub fn captures(&self, text: &str, anchored: bool) -> Option<Vec<Option<String>>> {
        let chars: Vec<char> = text.chars().collect();
        let mut matcher = Matcher { s: &chars, flags: self.flags, steps: 0 };
        let last = if anchored { 0 } else { chars.len() };
        for start in 0..=last {
            let mut caps: Caps = vec![None; self.groups + 1];
            let mut found: Option<Caps> = None;
            if matcher.m(&[&self.node], start, &mut caps, &mut |_, end, caps| {
                let mut all = caps.clone();
                all[0] = Some((start, end));
                found = Some(all);
                true
            }) {
                let caps = found.unwrap();
                return Some(caps.iter().map(|c| c.map(|(a, b)| chars[a..b].iter().collect())).collect());
            }
        }
        None
    }

    /// `pattern.findall(text)` for a pattern with one group: that group of every non-overlapping match.
    pub fn findall_group1(&self, text: &str) -> Vec<String> {
        let chars: Vec<char> = text.chars().collect();
        let mut out = Vec::new();
        let mut start = 0;
        while start <= chars.len() {
            let mut matcher = Matcher { s: &chars, flags: self.flags, steps: 0 };
            let mut caps: Caps = vec![None; self.groups + 1];
            let mut found: Option<(usize, Caps)> = None;
            let hit = matcher.m(&[&self.node], start, &mut caps, &mut |_, end, caps| {
                found = Some((end, caps.clone()));
                true
            });
            if hit {
                let (end, caps) = found.unwrap();
                if let Some(Some((a, b))) = caps.get(1) {
                    out.push(chars[*a..*b].iter().collect());
                }
                start = if end > start { end } else { start + 1 };
            } else {
                start += 1;
            }
        }
        out
    }

    /// `pattern.search(text) is not None`
    pub fn is_match(&self, text: &str) -> bool {
        let chars: Vec<char> = text.chars().collect();
        let mut matcher = Matcher { s: &chars, flags: self.flags, steps: 0 };
        for start in 0..=chars.len() {
            let mut caps: Caps = vec![None; self.groups + 1];
            if matcher.m(&[&self.node], start, &mut caps, &mut |_, _, _| true) {
                return true;
            }
        }
        false
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn found(p: &str, t: &str) -> bool {
        compile(p).unwrap().is_match(t)
    }

    #[test]
    fn matches_like_python() {
        assert!(found("^Tut.*_Title$", "Tutorial_Title"));
        assert!(found("(?i)error", "An ERROR here"));
        assert!(found(r"\d{3}-\d+", "id 123-4"));
        assert!(!found(r"^\d{3}$", "1234"));
        assert!(found(r"(a|b)\1", "xbb"));
        assert!(found(r"foo(?!bar)", "foobaz"));
        assert!(!found(r"foo(?!bar)", "foobar"));
        assert!(found(r"(?<=\$)\d+", "cost $42"));
        assert!(found(r"a.*?b", "a__b__b"));
        assert!(found(r"[^a-c]", "abcd"));
        assert!(found("x$", "x\n"));
        assert!(found(r"(a*)*b", "aaab"));
        assert!(!found(r"(a*)*b", "aaaa"));
    }

    #[test]
    fn errors_like_python() {
        let e = |p: &str| compile(p).err().unwrap().0;
        assert_eq!(e("("), "missing ), unterminated subpattern at position 0");
        assert_eq!(e(")"), "unbalanced parenthesis at position 0");
        assert_eq!(e("*a"), "nothing to repeat at position 0");
        assert_eq!(e("[a"), "unterminated character set at position 0");
        assert_eq!(e(r"\q"), "bad escape \\q at position 0");
        assert_eq!(e("(?P<x"), "missing >, unterminated name at position 4");
        assert_eq!(e("a**"), "multiple repeat at position 2");
    }
}
