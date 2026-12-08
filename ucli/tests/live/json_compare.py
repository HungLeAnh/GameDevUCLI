"""Field-for-field comparison of a command's `--json` output against its golden.

Paths are rooted at `data` (the `--json` document is the reply's `data`): `data.items[0].name`. Every leaf is
compared exactly: same keys in the same order, same list lengths, same JSON types, same values. The only exception
is a leaf whose path has a rule in the rule table (`tests/live/goldens/volatile.toml`): its value differs from run
to run by nature (an instance id, a timestamp, a counter), so instead of equality it must satisfy its rule. `[*]` in
a rule path matches any list index (`data.items[*].instanceID`); `.*` matches any key path below an object, alone
(`data.counters.*`, for a map of named figures) or before a suffix (`data.counters.*_unit`). When several rule paths
match a leaf, the longest (most specific) one applies. No leaf is ever exempt: a rule is a real check.

Rules (`RULES`):
  instance_id          a non-zero int; and across the reply's instance-id leaves, two leaves hold the same id
                       exactly when they do in the golden (the same object stays the same, different stay different)
  guid                 an asset GUID created during the run: 32 lowercase hex digits; the same agreement as
                       instance_id across the reply's guid leaves
  unix_ms              an int inside the run's window: since - skew <= v <= until + skew
  unix_ms_past         an int that may predate the run (compile / reload / phase times): 0 < v <= until + skew
  iso_time             an ISO-8601 UTC string (`...T...Z` or `+00:00`) that is not in the future (<= until + skew)
  sequence             a positive int; strictly greater than the same leaf of an `earlier` reply when one is given
  non_negative_number  an int or float >= 0 (memory, counters, frame times)
  job_id               a 32-digit lowercase hex string
  duration             a number of seconds, 0 <= v <= the run window's length + skew
  port                 a TCP port in the bridge's range (`ports`: 6500-6599 for ucli's own bridge)
  exact                compared exactly: for the fixed leaves under a broader wildcard rule (a counter's unit)
  any_order            (on a list) the same items, each compared as above, in any order: for lists whose order
                       is an enumeration order the Editor does not keep stable (e.g. open windows)

A golden leaf that is null is compared exactly whatever its rule: a rule describes a value, not its absence.
"""
from __future__ import annotations

import re
from dataclasses import dataclass, field
from datetime import datetime
from typing import Any, Callable, Mapping

ROOT = "data"
VALUE_RULES = ("instance_id", "guid", "unix_ms", "unix_ms_past", "iso_time", "sequence", "non_negative_number",
               "job_id", "duration", "port")
RULES = VALUE_RULES + ("exact", "any_order")
TIME_RULES = ("unix_ms", "unix_ms_past", "iso_time", "duration")
DEFAULT_SKEW_MS = 2000
ISO_UTC = re.compile(r"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|\+00:00)$")
HEX32 = re.compile(r"^[0-9a-f]{32}$")
IDENTITY_RULES = ("instance_id", "guid")
BRIDGE_PORTS = range(6500, 6600)  # ucli's own bridge (BridgeHost.FirstPort..LastPort)


@dataclass(frozen=True)
class RunWindow:
    """When the compared reply was produced, in Unix ms: from just before the command ran to just after."""
    since_ms: int
    until_ms: int
    skew_ms: int = DEFAULT_SKEW_MS


def compare(expected: Any, actual: Any, rules: Mapping[str, str] | None = None, window: RunWindow | None = None,
            earlier: Any = None, ports: range = BRIDGE_PORTS) -> list[str]:
    """One line per difference or rule violation; empty when `actual` matches the golden `expected`.

    `rules` maps a JSON path to a rule name. `window` is required when a time rule is used. `earlier` is the same
    command's reply from an earlier call in the same test, for the `sequence` rule's "strictly greater". `ports` is
    the `port` rule's range."""
    checker = _Checker(_compiled(rules or {}), window, earlier, ports)
    checker.walk(ROOT, expected, actual)
    checker.check_identities()
    return checker.out


def leaf_differences(first: Any, second: Any) -> list[str]:
    """Paths whose values differ between two runs of the same command (the candidates for a rule)."""
    return [line.split(":", 1)[0] for line in compare(first, second)]


def load_rules(table: Mapping[str, Any], command: str) -> dict[str, str]:
    """The `[json."<command>"]` table of the parsed rule file: JSON path -> rule name (validated)."""
    rules = dict(table.get("json", {}).get(command, {}))
    _compiled(rules)
    return rules


@dataclass
class _IdentityLeaf:
    rule: str
    path: str
    expected: Any
    actual: Any


@dataclass
class _Checker:
    rules: list[tuple[re.Pattern, str]]
    window: RunWindow | None
    earlier: Any
    ports: range = BRIDGE_PORTS
    out: list[str] = field(default_factory=list)
    identities: list[_IdentityLeaf] = field(default_factory=list)

    def __post_init__(self) -> None:
        needs_window = sorted({rule for _, rule in self.rules if rule in TIME_RULES})
        if needs_window and self.window is None:
            raise ValueError(f"rules {needs_window} need a RunWindow")

    def walk(self, path: str, expected: Any, actual: Any) -> None:
        rule = self.rule_of(path)
        if rule not in (None, "exact") and expected is not None:
            self.check_rule(path, rule, expected, actual)
        elif _type_name(expected) != _type_name(actual):
            self.out.append(f"{path}: expected {_type_name(expected)} {_short(expected)}, "
                            f"got {_type_name(actual)} {_short(actual)}")
        elif isinstance(expected, dict):
            self.walk_object(path, expected, actual)
        elif isinstance(expected, list):
            self.walk_list(path, expected, actual)
        elif expected != actual:
            self.out.append(f"{path}: expected {_short(expected)}, got {_short(actual)}")

    def walk_object(self, path: str, expected: dict, actual: dict) -> None:
        if list(expected) != list(actual) and set(expected) == set(actual):
            self.out.append(f"{path}: key order differs: expected {list(expected)}, got {list(actual)}")
        for key in expected:
            if key not in actual:
                self.out.append(f"{path}.{key}: missing")
            else:
                self.walk(f"{path}.{key}", expected[key], actual[key])
        for key in actual:
            if key not in expected:
                self.out.append(f"{path}.{key}: unexpected key")

    def walk_list(self, path: str, expected: list, actual: list) -> None:
        if len(expected) != len(actual):
            self.out.append(f"{path}: expected {len(expected)} items, got {len(actual)}")
        for index, (left, right) in enumerate(zip(expected, actual)):
            self.walk(f"{path}[{index}]", left, right)

    def walk_any_order(self, path: str, expected: Any, actual: Any) -> None:
        """Pairs each golden item with the first unpaired actual item it matches, then compares the pairs."""
        if not isinstance(expected, list) or not isinstance(actual, list):
            self.out.append(f"{path}: any_order: expected two lists, got {_type_name(expected)} / {_type_name(actual)}")
            return
        if len(expected) != len(actual):
            self.out.append(f"{path}: expected {len(expected)} items, got {len(actual)}")
        unpaired = list(range(len(actual)))
        for index, item in enumerate(expected):
            item_path = f"{path}[{index}]"
            match = next((j for j in unpaired if self.matches(item_path, item, actual[j])), None)
            if match is None:
                self.out.append(f"{item_path}: any_order: no item matches {_short(item)}")
                continue
            unpaired.remove(match)
            self.walk(item_path, item, actual[match])
        for j in unpaired if len(expected) == len(actual) else []:
            self.out.append(f"{path}: any_order: unexpected item {_short(actual[j])}")

    def matches(self, path: str, expected: Any, actual: Any) -> bool:
        trial = _Checker(self.rules, self.window, self.earlier, self.ports)
        trial.walk(path, expected, actual)
        return not trial.out

    def rule_of(self, path: str) -> str | None:
        return next((rule for pattern, rule in self.rules if pattern.match(path)), None)

    def check_rule(self, path: str, rule: str, expected: Any, actual: Any) -> None:
        if rule == "any_order":
            self.walk_any_order(path, expected, actual)
            return
        if rule in IDENTITY_RULES:
            self.identities.append(_IdentityLeaf(rule, path, expected, actual))
        problem = _CHECKS[rule](self, path, actual)
        if problem:
            self.out.append(f"{path}: {rule}: {problem}, got {_short(actual)}")

    def check_identities(self) -> None:
        """Same id in the golden <=> same id now, for every pair of instance-id (or guid) leaves of the reply."""
        for rule in IDENTITY_RULES:
            leaves = [leaf for leaf in self.identities if leaf.rule == rule]
            for i, first in enumerate(leaves):
                for second in leaves[i + 1:]:
                    was_same = first.expected == second.expected
                    if was_same != (first.actual == second.actual):
                        relation = "the same object" if was_same else "different objects"
                        self.out.append(f"{first.path} / {second.path}: {rule}: expected {relation} "
                                        f"(as in the golden), got {_short(first.actual)} / {_short(second.actual)}")

    # ---- the rules: each returns the problem, or None when the value satisfies it -------------------------------

    def instance_id(self, path: str, value: Any) -> str | None:
        return None if _is_int(value) and value != 0 else "expected a non-zero int"

    def guid(self, path: str, value: Any) -> str | None:
        return None if isinstance(value, str) and HEX32.match(value) else "expected 32 lowercase hex digits"

    def unix_ms(self, path: str, value: Any) -> str | None:
        if not _is_int(value):
            return "expected an int"
        low, high = self.window.since_ms - self.window.skew_ms, self._latest_ms()
        return None if low <= value <= high else f"expected within the run [{low}, {high}]"

    def unix_ms_past(self, path: str, value: Any) -> str | None:
        if not _is_int(value):
            return "expected an int"
        return None if 0 < value <= self._latest_ms() else f"expected in (0, {self._latest_ms()}]"

    def iso_time(self, path: str, value: Any) -> str | None:
        if not isinstance(value, str) or not ISO_UTC.match(value):
            return "expected an ISO-8601 UTC time (...T...Z)"
        moment_ms = datetime.fromisoformat(value).timestamp() * 1000
        return None if moment_ms <= self._latest_ms() else "expected not in the future"

    def sequence(self, path: str, value: Any) -> str | None:
        if not _is_int(value) or value <= 0:
            return "expected a positive int"
        previous = _value_at(self.earlier, path)
        if _is_int(previous) and value <= previous:
            return f"expected greater than the earlier call's {previous}"
        return None

    def non_negative_number(self, path: str, value: Any) -> str | None:
        return None if _is_number(value) and value >= 0 else "expected a number >= 0"

    def job_id(self, path: str, value: Any) -> str | None:
        return None if isinstance(value, str) and HEX32.match(value) else "expected 32 lowercase hex digits"

    def duration(self, path: str, value: Any) -> str | None:
        longest = (self.window.until_ms - self.window.since_ms + self.window.skew_ms) / 1000
        if not _is_number(value):
            return "expected a number of seconds"
        return None if 0 <= value <= longest else f"expected in [0, {longest}] s"

    def port(self, path: str, value: Any) -> str | None:
        if not _is_int(value):
            return "expected an int"
        return None if value in self.ports else f"expected a port in [{self.ports.start}, {self.ports.stop - 1}]"

    def _latest_ms(self) -> int:
        return self.window.until_ms + self.window.skew_ms


_CHECKS: dict[str, Callable[[_Checker, str, Any], str | None]] = {name: getattr(_Checker, name) for name in VALUE_RULES}


def _compiled(rules: Mapping[str, str]) -> list[tuple[re.Pattern, str]]:
    unknown = {rule for rule in rules.values() if rule not in RULES}
    if unknown:
        raise ValueError(f"unknown rule(s) {sorted(unknown)}; known: {', '.join(RULES)}")
    most_specific_first = sorted(rules.items(), key=lambda item: len(item[0]), reverse=True)
    return [(_pattern_of(path), rule) for path, rule in most_specific_first]


def _pattern_of(rule_path: str) -> re.Pattern:
    escaped = re.escape(rule_path).replace(re.escape("[*]"), r"\[\d+\]").replace(re.escape(".*"), r"\..+")
    return re.compile("^" + escaped + "$")


def _value_at(document: Any, path: str) -> Any:
    """The value at a concrete path (`data.a[0].b`) of a document; None when it is not there."""
    current = document
    for key, index in re.findall(r"\.([^.\[]+)|\[(\d+)\]", path[len(ROOT):]):
        try:
            current = current[int(index)] if index else current[key]
        except (LookupError, TypeError):
            return None
    return current


def _is_int(value: Any) -> bool:
    return isinstance(value, int) and not isinstance(value, bool)


def _is_number(value: Any) -> bool:
    return isinstance(value, (int, float)) and not isinstance(value, bool)


def _type_name(value: Any) -> str:
    if value is None:
        return "null"
    if isinstance(value, bool):
        return "bool"
    if isinstance(value, int):
        return "int"
    if isinstance(value, float):
        return "float"
    if isinstance(value, str):
        return "string"
    if isinstance(value, list):
        return "list"
    return "object"


def _short(value: Any, limit: int = 60) -> str:
    text = repr(value)
    return text if len(text) <= limit else text[:limit - 3] + "..."
