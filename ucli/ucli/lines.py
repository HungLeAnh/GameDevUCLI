"""Tokenizing one ucli command line (used by batch, and later by replay and aliases)."""
from __future__ import annotations

from .context import usage_error


def is_blank_or_comment(line: str) -> bool:
    stripped = line.strip()
    return not stripped or stripped.startswith("#")


def split_line(line: str) -> list[str]:
    """Whitespace-separated tokens with '...' and "..." quoting. Backslashes stay literal (Windows
    paths); inside double quotes only \\" is an escape. Quoting also works mid-token: name="A B"."""
    tokens: list[str] = []
    current: list[str] = []
    in_token = False
    quote = ""
    chars = iter(enumerate(line))
    for index, char in chars:
        if quote:
            if char == quote:
                quote = ""
            elif quote == '"' and char == "\\" and line[index + 1:index + 2] == '"':
                current.append('"')
                next(chars)
            else:
                current.append(char)
        elif char in "\"'":
            quote, in_token = char, True
        elif char.isspace():
            if in_token:
                tokens.append("".join(current))
                current, in_token = [], False
        else:
            current.append(char)
            in_token = True
    if quote:
        raise usage_error(f"unterminated {quote} quote")
    if in_token:
        tokens.append("".join(current))
    return tokens
