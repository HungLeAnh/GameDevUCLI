"""Line-for-line comparison of a command's text output against its golden, with the same rules as the JSON one.

The text renderer prints the same leaves as `--json`, as `key: value` or `key=value` tokens. A token whose value
differs from run to run by nature (an instance id, a port, a time) is captured by a pattern and must satisfy its
rule (`json_compare`'s rules: `instance_id`, `port`, `unix_ms`, ...); everything else on the line, and every other
line, is compared exactly. Instance ids and GUIDs keep their same/different agreement with the golden, as in JSON.

A command's patterns come from two places (`text_rules`):
  - derived from its `[json."<command>"]` rules: a rule on a leaf named `instanceID` also covers the text tokens
    `instanceID: <v>` and `instanceID=<v>`;
  - its `[text."<command>"]` table in `volatile.toml`: a regular expression with one capture group -> rule name,
    for tokens the renderer words differently (`port=6500` in `ready ... port=6500 play=no`), names that are keys of
    a map (profiler counters) or bare list items (`- <guid>` under `assetGUIDs:`). A pattern with the rule
    `any_order` (no capture group) marks the first line of each item of a list whose order the Editor does not keep
    stable (`^-$` for the open windows): the items may then come in any order, each still compared as above.
"""
from __future__ import annotations

import re
from dataclasses import dataclass
from typing import Any, Mapping

from .json_compare import (
    BRIDGE_PORTS, IDENTITY_RULES, TIME_RULES, VALUE_RULES, RunWindow, _CHECKS, _Checker, _IdentityLeaf,
)

INT_RULES = ("instance_id", "unix_ms", "unix_ms_past", "sequence", "port")
NUMBER_RULES = ("non_negative_number", "duration")
_INT = r"-?\d+"
_NUMBER = r"-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?"
_WORD = r"[^\s,;)\]}]+"
LINE_BREAK = chr(10)


@dataclass(frozen=True)
class _Token:
    line: int
    rule: str
    text: str

    @property
    def where(self) -> str:
        return f"text line {self.line}"


def text_rules(table: Mapping[str, Any], command: str) -> dict[str, str]:
    """A command's text patterns (regex with one capture group -> rule): its `[text]` table plus those derived from
    its `[json]` rules. Validated."""
    rules = {_derived_pattern(key, rule): rule for key, rule in _derivable(table.get("json", {}).get(command, {}))}
    rules.update(table.get("text", {}).get(command, {}))
    _compiled(rules)
    return rules


def compare_text(expected: str, actual: str, rules: Mapping[str, str] | None = None,
                 window: RunWindow | None = None, earlier: str | None = None,
                 ports: range = BRIDGE_PORTS) -> list[str]:
    """One line per difference or rule violation; empty when `actual` matches the golden `expected`.

    `rules` maps a pattern to a rule name (see `text_rules`); `window` is required when a time rule is used;
    `earlier` is the same command's output from an earlier call, for the `sequence` rule's "strictly greater"."""
    compiled = _compiled({pattern: rule for pattern, rule in (rules or {}).items() if rule != "any_order"})
    item_starts = [re.compile(pattern) for pattern, rule in (rules or {}).items() if rule == "any_order"]
    if item_starts:
        actual = _in_golden_order(expected, actual, item_starts[0], compiled)
    if window is None and any(rule in TIME_RULES for _, rule in compiled):
        raise ValueError("time rules need a RunWindow")
    golden_lines, golden_tokens = _masked(expected, compiled)
    actual_lines, actual_tokens = _masked(actual, compiled)
    problems = _line_differences(golden_lines, actual_lines)
    if problems:
        return problems
    checker = _Checker([], window, None, ports)
    earlier_tokens = _masked(earlier, compiled)[1] if earlier is not None else []
    for index, (golden, token) in enumerate(zip(golden_tokens, actual_tokens)):
        _check_token(checker, index, golden, token, earlier_tokens[index] if index < len(earlier_tokens) else None)
    checker.check_identities()
    return checker.out


def _check_token(checker: _Checker, index: int, golden: _Token, token: _Token, earlier: _Token | None) -> None:
    value, problem = _parsed(token)
    if problem is None:
        problem = _CHECKS[token.rule](checker, token.where, value)
    if problem is None and token.rule == "sequence" and earlier is not None:
        problem = _not_greater(value, earlier)
    if problem:
        checker.out.append(f"{token.where}: {token.rule}: {problem}, got {token.text!r}")
    if token.rule in IDENTITY_RULES:
        checker.identities.append(
            _IdentityLeaf(token.rule, f"{token.where} {token.rule}#{index}", _parsed(golden)[0], value))


def _compiled(rules: Mapping[str, str]) -> list[tuple[re.Pattern, str]]:
    compiled = []
    for pattern, rule in rules.items():
        if rule == "any_order":
            re.compile(pattern)
            continue
        if rule not in VALUE_RULES:
            known = ", ".join(VALUE_RULES + ("any_order",))
            raise ValueError(f"unknown text rule {rule!r} for {pattern!r}; known: {known}")
        regex = re.compile(pattern)
        if regex.groups != 1:
            raise ValueError(f"text pattern {pattern!r} needs exactly one capture group, has {regex.groups}")
        compiled.append((regex, rule))
    return compiled


def _masked(text: str, compiled: list[tuple[re.Pattern, str]]) -> tuple[list[str], list[_Token]]:
    """Each line with its captured values replaced by `<rule>`, and the captured tokens in reading order."""
    lines, tokens = [], []
    for number, line in enumerate(text.splitlines(), 1):
        spans = sorted((match.start(1), match.end(1), rule)
                       for regex, rule in compiled for match in regex.finditer(line) if match.start(1) >= 0)
        masked, position = [], 0
        for start, end, rule in spans:
            if start < position:
                continue  # overlaps a token already taken: the first one wins
            masked.append(line[position:start] + f"<{rule}>")
            tokens.append(_Token(number, rule, line[start:end]))
            position = end
        lines.append("".join(masked) + line[position:])
    return lines, tokens


def _in_golden_order(expected: str, actual: str, item_start: re.Pattern,
                     compiled: list[tuple[re.Pattern, str]]) -> str:
    """`actual` with its list items moved into the golden's order: each golden item takes the first unused actual
    item that reads the same once tokens are masked; unmatched items keep their order at the end."""
    _, golden_items = _items(expected, item_start)
    head, items = _items(actual, item_start)
    masked = [_masked(LINE_BREAK.join(item), compiled)[0] for item in items]
    ordered, unused = [], list(range(len(items)))
    for golden_item in golden_items:
        target = _masked(LINE_BREAK.join(golden_item), compiled)[0]
        match = next((index for index in unused if masked[index] == target), None)
        if match is not None:
            unused.remove(match)
            ordered.append(items[match])
    ordered += [items[index] for index in unused]
    return LINE_BREAK.join(head + [line for item in ordered for line in item])


def _items(text: str, item_start: re.Pattern) -> tuple[list[str], list[list[str]]]:
    head, items = [], []
    for line in text.splitlines():
        if item_start.search(line):
            items.append([line])
        elif items:
            items[-1].append(line)
        else:
            head.append(line)
    return head, items


def _line_differences(golden: list[str], actual: list[str]) -> list[str]:
    problems = [f"text line {number}: expected {left!r}, got {right!r}"
                for number, (left, right) in enumerate(zip(golden, actual), 1) if left != right]
    if len(golden) != len(actual):
        problems.append(f"text: expected {len(golden)} lines, got {len(actual)}")
    return problems


def _parsed(token: _Token) -> tuple[Any, str | None]:
    """The token's value as the rule reads it (int, number or string), or the reason it cannot be read."""
    if token.rule in INT_RULES:
        return (int(token.text), None) if re.fullmatch(_INT, token.text) else (None, "expected an int")
    if token.rule in NUMBER_RULES:
        if not re.fullmatch(_NUMBER, token.text):
            return None, "expected a number"
        return (int(token.text) if re.fullmatch(_INT, token.text) else float(token.text)), None
    return token.text, None


def _not_greater(value: int, earlier: _Token) -> str | None:
    previous, problem = _parsed(earlier)
    if problem is None and value <= previous:
        return f"expected greater than the earlier call's {previous}"
    return None


def _derivable(json_rules: Mapping[str, str]):
    """(leaf name, rule) for each JSON rule on a named leaf. Wildcard keys, list rules and bare list items
    (`data.assetGUIDs[*]`, printed as `- <value>` lines under their key) have no `key: value` text form: their
    patterns go in the `[text]` table."""
    for path, rule in json_rules.items():
        if path.endswith("[*]"):
            continue
        key = path.rsplit(".", 1)[-1].replace("[*]", "")
        if rule in VALUE_RULES and key and "*" not in key and key != "data":
            yield key, rule


def _derived_pattern(key: str, rule: str) -> str:
    value = _INT if rule in INT_RULES else _NUMBER if rule in NUMBER_RULES else _WORD
    return rf"(?<![\w.]){re.escape(key)}(?:: |=)({value})"
