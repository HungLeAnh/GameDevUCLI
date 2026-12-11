//! A small XML reader for NUnit result files (what `xml.etree.ElementTree.parse` gives `btest`): elements with
//! attributes and text. Errors carry expat's message and position (`no element found: line 1, column 0`).

pub struct Element {
    pub tag: String,
    pub attrs: Vec<(String, String)>,
    pub text: String,
    pub children: Vec<Element>,
}

impl Element {
    pub fn get(&self, name: &str) -> Option<&str> {
        self.attrs.iter().find(|(k, _)| k == name).map(|(_, v)| v.as_str())
    }
    /// `root.iter(tag)`: this element and its descendants in document order.
    pub fn iter<'a>(&'a self, tag: &str, out: &mut Vec<&'a Element>) {
        if self.tag == tag {
            out.push(self);
        }
        for child in &self.children {
            child.iter(tag, out);
        }
    }
    pub fn find(&self, tag: &str) -> Option<&Element> {
        self.children.iter().find(|c| c.tag == tag)
    }
}

struct Reader {
    s: Vec<char>,
    i: usize,
}

impl Reader {
    fn pos(&self, at: usize) -> String {
        let before = &self.s[..at.min(self.s.len())];
        let line = before.iter().filter(|c| **c == '\n').count() + 1;
        let column = match before.iter().rposition(|c| *c == '\n') {
            Some(nl) => at - nl - 1,
            None => at,
        };
        format!("line {line}, column {column}")
    }
    fn fail(&self, msg: &str, at: usize) -> String {
        format!("{msg}: {}", self.pos(at))
    }
    fn starts(&self, text: &str) -> bool {
        text.chars().enumerate().all(|(k, c)| self.s.get(self.i + k) == Some(&c))
    }
    fn skip_ws(&mut self) {
        while self.s.get(self.i).map_or(false, |c| c.is_whitespace()) {
            self.i += 1;
        }
    }
    fn skip_until(&mut self, end: &str, start: usize) -> Result<(), String> {
        while self.i < self.s.len() {
            if self.starts(end) {
                self.i += end.chars().count();
                return Ok(());
            }
            self.i += 1;
        }
        Err(self.fail("unclosed token", start))
    }
    /// Comments, processing instructions, a doctype and whitespace between elements.
    fn skip_misc(&mut self) -> Result<(), String> {
        loop {
            self.skip_ws();
            let start = self.i;
            if self.starts("<?") {
                self.skip_until("?>", start)?;
            } else if self.starts("<!--") {
                self.skip_until("-->", start)?;
            } else if self.starts("<!DOCTYPE") {
                self.skip_until(">", start)?;
            } else {
                return Ok(());
            }
        }
    }
    fn name(&mut self) -> String {
        let start = self.i;
        while self.s.get(self.i).map_or(false, |c| c.is_alphanumeric() || "_-.:".contains(*c)) {
            self.i += 1;
        }
        self.s[start..self.i].iter().collect()
    }
    fn entity(&mut self, out: &mut String) -> Result<(), String> {
        let start = self.i;
        self.i += 1;
        let name_start = self.i;
        while self.s.get(self.i).map_or(false, |c| *c != ';' && !c.is_whitespace() && *c != '<') {
            self.i += 1;
        }
        if self.s.get(self.i) != Some(&';') {
            return Err(self.fail("not well-formed (invalid token)", start));
        }
        let name: String = self.s[name_start..self.i].iter().collect();
        self.i += 1;
        let c = match name.as_str() {
            "lt" => Some('<'),
            "gt" => Some('>'),
            "amp" => Some('&'),
            "quot" => Some('"'),
            "apos" => Some('\''),
            n if n.starts_with("#x") => u32::from_str_radix(&n[2..], 16).ok().and_then(char::from_u32),
            n if n.starts_with('#') => n[1..].parse::<u32>().ok().and_then(char::from_u32),
            _ => return Err(self.fail("undefined entity", start)),
        };
        match c {
            Some(c) => {
                out.push(c);
                Ok(())
            }
            None => Err(self.fail("reference to invalid character number", start)),
        }
    }
    fn element(&mut self) -> Result<Element, String> {
        let open = self.i;
        self.i += 1;
        let tag = self.name();
        if tag.is_empty() {
            return Err(self.fail("not well-formed (invalid token)", self.i));
        }
        let mut attrs = Vec::new();
        loop {
            self.skip_ws();
            match self.s.get(self.i) {
                None => return Err(self.fail("unclosed token", open)),
                Some('/') if self.s.get(self.i + 1) == Some(&'>') => {
                    self.i += 2;
                    return Ok(Element { tag, attrs, text: String::new(), children: Vec::new() });
                }
                Some('>') => {
                    self.i += 1;
                    break;
                }
                _ => {}
            }
            let name_at = self.i;
            let name = self.name();
            if name.is_empty() {
                return Err(self.fail("not well-formed (invalid token)", name_at));
            }
            self.skip_ws();
            if self.s.get(self.i) != Some(&'=') {
                return Err(self.fail("not well-formed (invalid token)", self.i));
            }
            self.i += 1;
            self.skip_ws();
            let quote = match self.s.get(self.i) {
                Some(q @ ('"' | '\'')) => *q,
                _ => return Err(self.fail("not well-formed (invalid token)", self.i)),
            };
            self.i += 1;
            let mut value = String::new();
            loop {
                match self.s.get(self.i) {
                    None => return Err(self.fail("unclosed token", open)),
                    Some(c) if *c == quote => {
                        self.i += 1;
                        break;
                    }
                    Some('&') => self.entity(&mut value)?,
                    Some('<') => return Err(self.fail("not well-formed (invalid token)", self.i)),
                    Some(c) => {
                        value.push(*c);
                        self.i += 1;
                    }
                }
            }
            attrs.push((name, value));
        }
        let mut text = String::new();
        let mut children = Vec::new();
        loop {
            match self.s.get(self.i) {
                None => return Err(self.fail("no element found", self.s.len())),
                Some('<') if self.starts("</") => {
                    let close = self.i;
                    self.i += 2;
                    let name = self.name();
                    self.skip_ws();
                    if name != tag || self.s.get(self.i) != Some(&'>') {
                        return Err(self.fail("mismatched tag", close + 2));
                    }
                    self.i += 1;
                    return Ok(Element { tag, attrs, text, children });
                }
                Some('<') if self.starts("<!--") => {
                    let start = self.i;
                    self.skip_until("-->", start)?;
                }
                Some('<') if self.starts("<![CDATA[") => {
                    let start = self.i;
                    self.i += 9;
                    let from = self.i;
                    self.skip_until("]]>", start)?;
                    if children.is_empty() {
                        text.extend(&self.s[from..self.i - 3]);
                    }
                }
                Some('<') if self.starts("<?") => {
                    let start = self.i;
                    self.skip_until("?>", start)?;
                }
                Some('<') => children.push(self.element()?),
                Some('&') => {
                    let mut piece = String::new();
                    self.entity(&mut piece)?;
                    if children.is_empty() {
                        text.push_str(&piece);
                    }
                }
                Some(c) => {
                    if children.is_empty() {
                        text.push(*c);
                    }
                    self.i += 1;
                }
            }
        }
    }
}

/// Parse a document; the error is ParseError's text.
pub fn parse(text: &str) -> Result<Element, String> {
    let mut r = Reader { s: text.trim_start_matches('\u{feff}').chars().collect(), i: 0 };
    r.skip_misc()?;
    if r.i >= r.s.len() {
        return Err(r.fail("no element found", r.s.len()));
    }
    if r.s[r.i] != '<' {
        return Err(r.fail("syntax error", r.i));
    }
    let root = r.element()?;
    let after = r.i;
    r.skip_misc()?;
    if r.i < r.s.len() {
        let _ = after;
        return Err(r.fail("junk after document element", r.i));
    }
    Ok(root)
}
