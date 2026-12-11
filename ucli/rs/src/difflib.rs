//! A port of the parts of Python's difflib that `diff` uses: `ndiff(a, b)` (Differ with IS_CHARACTER_JUNK),
//! keeping the `- ` / `+ ` lines in the order Differ yields them.

use std::collections::HashMap;
use std::hash::Hash;

struct Matcher<'a, T: Eq + Hash + Clone> {
    a: &'a [T],
    b: &'a [T],
    b2j: HashMap<T, Vec<usize>>,
    bjunk: Vec<T>,
    fullbcount: Option<HashMap<T, usize>>,
    blocks: Option<Vec<(usize, usize, usize)>>,
}

impl<'a, T: Eq + Hash + Clone> Matcher<'a, T> {
    fn new(a: &'a [T], b: &'a [T], isjunk: Option<fn(&T) -> bool>) -> Self {
        let mut b2j: HashMap<T, Vec<usize>> = HashMap::new();
        for (i, elt) in b.iter().enumerate() {
            b2j.entry(elt.clone()).or_default().push(i);
        }
        let mut bjunk = Vec::new();
        if let Some(isjunk) = isjunk {
            let junk: Vec<T> = b2j.keys().filter(|k| isjunk(k)).cloned().collect();
            for elt in junk {
                b2j.remove(&elt);
                bjunk.push(elt);
            }
        }
        let n = b.len();
        if n >= 200 {
            let ntest = n / 100 + 1;
            let popular: Vec<T> = b2j.iter().filter(|(_, idx)| idx.len() > ntest).map(|(k, _)| k.clone()).collect();
            for elt in popular {
                b2j.remove(&elt);
            }
        }
        Matcher { a, b, b2j, bjunk, fullbcount: None, blocks: None }
    }

    fn is_junk(&self, x: &T) -> bool {
        self.bjunk.contains(x)
    }

    fn find_longest_match(&self, alo: usize, ahi: usize, blo: usize, bhi: usize) -> (usize, usize, usize) {
        let (a, b) = (self.a, self.b);
        let (mut besti, mut bestj, mut bestsize) = (alo, blo, 0usize);
        let mut j2len: HashMap<usize, usize> = HashMap::new();
        for i in alo..ahi {
            let mut newj2len: HashMap<usize, usize> = HashMap::new();
            if let Some(indices) = self.b2j.get(&a[i]) {
                for &j in indices {
                    if j < blo {
                        continue;
                    }
                    if j >= bhi {
                        break;
                    }
                    let k = if j > 0 { j2len.get(&(j - 1)).copied().unwrap_or(0) } else { 0 } + 1;
                    newj2len.insert(j, k);
                    if k > bestsize {
                        besti = i + 1 - k;
                        bestj = j + 1 - k;
                        bestsize = k;
                    }
                }
            }
            j2len = newj2len;
        }
        while besti > alo && bestj > blo && !self.is_junk(&b[bestj - 1]) && a[besti - 1] == b[bestj - 1] {
            besti -= 1;
            bestj -= 1;
            bestsize += 1;
        }
        while besti + bestsize < ahi
            && bestj + bestsize < bhi
            && !self.is_junk(&b[bestj + bestsize])
            && a[besti + bestsize] == b[bestj + bestsize]
        {
            bestsize += 1;
        }
        while besti > alo && bestj > blo && self.is_junk(&b[bestj - 1]) && a[besti - 1] == b[bestj - 1] {
            besti -= 1;
            bestj -= 1;
            bestsize += 1;
        }
        while besti + bestsize < ahi
            && bestj + bestsize < bhi
            && self.is_junk(&b[bestj + bestsize])
            && a[besti + bestsize] == b[bestj + bestsize]
        {
            bestsize += 1;
        }
        (besti, bestj, bestsize)
    }

    fn matching_blocks(&mut self) -> Vec<(usize, usize, usize)> {
        if let Some(blocks) = &self.blocks {
            return blocks.clone();
        }
        let (la, lb) = (self.a.len(), self.b.len());
        let mut queue = vec![(0, la, 0, lb)];
        let mut blocks = Vec::new();
        while let Some((alo, ahi, blo, bhi)) = queue.pop() {
            let (i, j, k) = self.find_longest_match(alo, ahi, blo, bhi);
            if k > 0 {
                blocks.push((i, j, k));
                if alo < i && blo < j {
                    queue.push((alo, i, blo, j));
                }
                if i + k < ahi && j + k < bhi {
                    queue.push((i + k, ahi, j + k, bhi));
                }
            }
        }
        blocks.sort();
        let (mut i1, mut j1, mut k1) = (0, 0, 0);
        let mut merged = Vec::new();
        for (i2, j2, k2) in blocks {
            if i1 + k1 == i2 && j1 + k1 == j2 {
                k1 += k2;
            } else {
                if k1 > 0 {
                    merged.push((i1, j1, k1));
                }
                (i1, j1, k1) = (i2, j2, k2);
            }
        }
        if k1 > 0 {
            merged.push((i1, j1, k1));
        }
        merged.push((la, lb, 0));
        self.blocks = Some(merged.clone());
        merged
    }

    fn opcodes(&mut self) -> Vec<(char, usize, usize, usize, usize)> {
        let (mut i, mut j) = (0, 0);
        let mut answer = Vec::new();
        for (ai, bj, size) in self.matching_blocks() {
            let tag = if i < ai && j < bj {
                'r'
            } else if i < ai {
                'd'
            } else if j < bj {
                'i'
            } else {
                ' '
            };
            if tag != ' ' {
                answer.push((tag, i, ai, j, bj));
            }
            i = ai + size;
            j = bj + size;
            if size > 0 {
                answer.push(('e', ai, i, bj, j));
            }
        }
        answer
    }

    fn ratio(&mut self) -> f64 {
        let matches: usize = self.matching_blocks().iter().map(|b| b.2).sum();
        calculate_ratio(matches, self.a.len() + self.b.len())
    }

    fn quick_ratio(&mut self) -> f64 {
        if self.fullbcount.is_none() {
            let mut counts = HashMap::new();
            for elt in self.b {
                *counts.entry(elt.clone()).or_insert(0usize) += 1;
            }
            self.fullbcount = Some(counts);
        }
        let full = self.fullbcount.as_ref().unwrap();
        let mut avail: HashMap<T, i64> = HashMap::new();
        let mut matches = 0;
        for elt in self.a {
            let numb = match avail.get(elt) {
                Some(n) => *n,
                None => full.get(elt).copied().unwrap_or(0) as i64,
            };
            avail.insert(elt.clone(), numb - 1);
            if numb > 0 {
                matches += 1;
            }
        }
        calculate_ratio(matches, self.a.len() + self.b.len())
    }

    fn real_quick_ratio(&self) -> f64 {
        let (la, lb) = (self.a.len(), self.b.len());
        calculate_ratio(la.min(lb), la + lb)
    }
}

fn calculate_ratio(matches: usize, length: usize) -> f64 {
    if length > 0 {
        2.0 * matches as f64 / length as f64
    } else {
        1.0
    }
}

fn is_character_junk(c: &char) -> bool {
    *c == ' ' || *c == '\t'
}

/// The `+ ` / `- ` entries of `difflib.ndiff(a, b)`, in order.
pub fn ndiff_changes(a: &[String], b: &[String]) -> Vec<String> {
    let mut out = Vec::new();
    let mut matcher = Matcher::new(a, b, None);
    for (tag, alo, ahi, blo, bhi) in matcher.opcodes() {
        match tag {
            'r' => fancy_replace(a, alo, ahi, b, blo, bhi, &mut out),
            'd' => dump('-', a, alo, ahi, &mut out),
            'i' => dump('+', b, blo, bhi, &mut out),
            _ => {}
        }
    }
    out
}

fn dump(tag: char, x: &[String], lo: usize, hi: usize, out: &mut Vec<String>) {
    if tag == ' ' {
        return;
    }
    for line in &x[lo..hi] {
        out.push(format!("{tag} {line}"));
    }
}

fn plain_replace(a: &[String], alo: usize, ahi: usize, b: &[String], blo: usize, bhi: usize, out: &mut Vec<String>) {
    if bhi - blo < ahi - alo {
        dump('+', b, blo, bhi, out);
        dump('-', a, alo, ahi, out);
    } else {
        dump('-', a, alo, ahi, out);
        dump('+', b, blo, bhi, out);
    }
}

fn fancy_replace(a: &[String], alo: usize, ahi: usize, b: &[String], blo: usize, bhi: usize, out: &mut Vec<String>) {
    let (mut best_ratio, cutoff) = (0.74f64, 0.75f64);
    let (mut best_i, mut best_j) = (0usize, 0usize);
    let mut eq: Option<(usize, usize)> = None;
    let a_chars: Vec<Vec<char>> = a.iter().map(|s| s.chars().collect()).collect();
    let b_chars: Vec<Vec<char>> = b.iter().map(|s| s.chars().collect()).collect();
    for j in blo..bhi {
        for i in alo..ahi {
            if a[i] == b[j] {
                if eq.is_none() {
                    eq = Some((i, j));
                }
                continue;
            }
            let mut cruncher = Matcher::new(&a_chars[i], &b_chars[j], Some(is_character_junk));
            if cruncher.real_quick_ratio() > best_ratio && cruncher.quick_ratio() > best_ratio {
                let ratio = cruncher.ratio();
                if ratio > best_ratio {
                    best_ratio = ratio;
                    best_i = i;
                    best_j = j;
                }
            }
        }
    }
    let identical = if best_ratio < cutoff {
        match eq {
            None => {
                plain_replace(a, alo, ahi, b, blo, bhi, out);
                return;
            }
            Some((i, j)) => {
                best_i = i;
                best_j = j;
                true
            }
        }
    } else {
        false
    };
    fancy_helper(a, alo, best_i, b, blo, best_j, out);
    if !identical {
        out.push(format!("- {}", a[best_i]));
        out.push(format!("+ {}", b[best_j]));
    }
    fancy_helper(a, best_i + 1, ahi, b, best_j + 1, bhi, out);
}

fn fancy_helper(a: &[String], alo: usize, ahi: usize, b: &[String], blo: usize, bhi: usize, out: &mut Vec<String>) {
    if alo < ahi {
        if blo < bhi {
            fancy_replace(a, alo, ahi, b, blo, bhi, out);
        } else {
            dump('-', a, alo, ahi, out);
        }
    } else if blo < bhi {
        dump('+', b, blo, bhi, out);
    }
}
