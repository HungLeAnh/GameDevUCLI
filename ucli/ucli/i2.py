"""I2 Localization language sources (`*.asset` YAML with `mTerms:`), read with a line-based parser for the
YAML subset Unity writes: `- Term: key` entries whose `Languages:` list holds one scalar per language
(plain, single-quoted, or double-quoted with escapes), long scalars folded over indented continuation lines.
Pure functions over text; no dependency on the rest of ucli."""
from __future__ import annotations

import re
from dataclasses import dataclass
from pathlib import Path
from typing import Iterator

TERMS_MARKER = "mTerms:"
LINE_BREAK = "\n"  # joins the physical lines of one multi-line quoted scalar
_SIMPLE_ESCAPES = {"n": "\n", "t": "\t", "r": "\r", "0": "\0", "a": "\a", "b": "\b", "f": "\f", "v": "\v",
                   "e": "\x1b", " ": " ", '"': '"', "/": "/", "\\": "\\", "N": "\x85", "_": "\xa0",
                   "L": "\u2028", "P": "\u2029"}
_ESCAPE = re.compile(r"\\(?:x(?P<x>[0-9A-Fa-f]{2})|u(?P<u>[0-9A-Fa-f]{4})|U(?P<U>[0-9A-Fa-f]{8})|(?P<char>.))", re.DOTALL)
_DOUBLE_QUOTED = re.compile(r'"(?:[^"\\]|\\.)*"', re.DOTALL)
_SINGLE_QUOTED = re.compile(r"'(?:[^']|'')*'", re.DOTALL)
_TERM_LINE = re.compile(r"^(\s*)- Term:\s?(.*)$")
_CODE_LINE = re.compile(r"^\s+Code:\s*(\S+)")


@dataclass(frozen=True)
class Term:
    key: str
    langs: dict[str, str]  # language code -> translation; languages without a translation are absent


def iter_terms(asset_path: Path) -> Iterator[Term]:
    lines = logical_lines(Path(asset_path).read_text(encoding="utf-8-sig", errors="replace").splitlines())
    return _terms(lines, language_codes(lines))


def language_codes(lines: list[str]) -> list[str]:
    """`Code:` of every `mLanguages` entry, in the order the Languages lists of the terms follow."""
    start = _index_of(lines, "mLanguages:")
    if start is None:
        return []
    base = _indent(lines[start])
    codes: list[str] = []
    for line in lines[start + 1:]:
        if line.strip() and _indent(line) <= base and not line.lstrip().startswith("- "):
            break
        match = _CODE_LINE.match(line)
        if match:
            codes.append(match.group(1))
    return codes


def logical_lines(lines: list[str]) -> list[str]:
    """Physical lines with every quoted scalar that runs over several lines joined into one entry
    (its lines separated by `\n`). Inside quotes YAML ignores indentation, so structure can only be read after this."""
    merged: list[str] = []
    open_entry: list[str] = []
    for line in lines:
        if not open_entry and not _may_open_quote(line):
            merged.append(line)
            continue
        open_entry.append(line)
        entry = LINE_BREAK.join(open_entry)
        if not _has_open_quote(entry):
            merged.append(entry)
            open_entry = []
    if open_entry:
        merged.append(LINE_BREAK.join(open_entry))
    return merged


def _may_open_quote(line: str) -> bool:
    return '"' in line or "'" in line


def decode_scalar(lines: list[str]) -> str:
    """The value of one YAML scalar given as its source lines (first line without the `- ` marker).
    Continuation lines fold into one with single spaces; quoted forms are unescaped."""
    text = _fold(lines)
    if text.startswith('"'):
        return _unescape_double_quoted(_strip_quotes(text, '"'))
    if text.startswith("'"):
        return _strip_quotes(text, "'").replace("''", "'")
    return text


def _terms(lines: list[str], codes: list[str]) -> Iterator[Term]:
    start = _index_of(lines, TERMS_MARKER)
    if start is None:
        return
    base = _indent(lines[start])
    entry: list[str] = []
    for line in lines[start + 1:]:
        if line.strip() and _indent(line) <= base and not line.lstrip().startswith("- "):
            break
        if _TERM_LINE.match(line) and entry:
            yield _term_from(entry, codes)
            entry = []
        entry.append(line)
    if entry:
        yield _term_from(entry, codes)


def _term_from(entry: list[str], codes: list[str]) -> Term:
    key = _TERM_LINE.match(entry[0]).group(2).strip()
    values = _language_values(entry[1:])
    return Term(key, {code: value for code, value in zip(codes, values) if value})


def _language_values(lines: list[str]) -> list[str]:
    """The decoded items of the `Languages:` list: `- ` lines at the list's indent start an item, deeper lines continue it."""
    header = next((i for i, line in enumerate(lines) if line.strip() == "Languages:"), None)
    if header is None:
        return []
    base = _indent(lines[header])
    items: list[list[str]] = []
    for line in lines[header + 1:]:
        if line.strip() and _indent(line) <= base and not line.lstrip().startswith("-"):
            break
        if _indent(line) == base and line.lstrip().startswith("-"):
            items.append(line.lstrip()[1:].lstrip(" ").split(LINE_BREAK))
        elif items:
            items[-1].extend(line.split(LINE_BREAK))
    return [decode_scalar(item) for item in items]


def _fold(lines: list[str]) -> str:
    """Join lines the way YAML folds them: stripped, one space between; each blank line becomes a newline;
    a line break after a trailing backslash (double-quoted escape) disappears."""
    text = ""
    blank_lines = 0
    for line in lines:
        piece = line.strip()
        if not piece:
            blank_lines += 1
        elif blank_lines:
            text += LINE_BREAK * blank_lines + piece
            blank_lines = 0
        elif text.endswith("\\") and not text.endswith("\\\\"):
            text = text[:-1] + piece
        else:
            text = f"{text} {piece}" if text else piece
    return text


def _has_open_quote(entry: str) -> bool:
    """True when the scalar that starts on the entry's first line opens a quote it has not closed yet."""
    first = entry.split(LINE_BREAK, 1)[0].strip()
    value = first[2:].lstrip() if first.startswith("- ") else _after_key(first)
    if value[:1] not in ('"', "'"):
        return False
    return not _closes_quote(entry[entry.index(value):], value[0])


def _after_key(line: str) -> str:
    key, separator, value = line.partition(": ")
    return value.strip() if separator and key.replace("_", "").isalnum() else ""


def _closes_quote(text: str, quote: str) -> bool:
    """Whether `text` (which starts with the opening quote) also holds the closing quote."""
    return (_DOUBLE_QUOTED if quote == '"' else _SINGLE_QUOTED).match(text) is not None


def _strip_quotes(text: str, quote: str) -> str:
    inner = text[1:]
    return inner[:-1] if inner.endswith(quote) else inner


def _unescape_double_quoted(text: str) -> str:
    return _ESCAPE.sub(_decode_escape, text)


def _decode_escape(match: re.Match) -> str:
    codepoint = match.group("x") or match.group("u") or match.group("U")
    if codepoint:
        return chr(int(codepoint, 16))
    return _SIMPLE_ESCAPES.get(match.group("char"), match.group("char"))


def _index_of(lines: list[str], marker: str) -> int | None:
    return next((i for i, line in enumerate(lines) if line.strip() == marker), None)


def _indent(line: str) -> int:
    return len(line) - len(line.lstrip(" "))
