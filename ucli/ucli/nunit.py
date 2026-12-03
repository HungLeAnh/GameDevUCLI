"""NUnit 3 result XML (Unity's `-testResults`) -> the payload shape `formatters.test_summary` prints for `test run`."""
from __future__ import annotations

import xml.etree.ElementTree as ET
from pathlib import Path

from .context import EXIT_FAILED, UcliError

_SKIPPED_RESULTS = ("skipped", "ignored", "inconclusive")


def summarize(xml_path: Path, label: str = "") -> dict:
    """`{status, label, result: {summary: {passed, failed, skipped, durationSeconds}, results: [failed tests]}}`.
    Counts come from the individual test cases, not from the suite totals, so they cannot disagree with the list."""
    try:
        root = ET.parse(xml_path).getroot()
    except (OSError, ET.ParseError) as exc:
        raise UcliError(f"cannot read test results {xml_path}: {exc}", EXIT_FAILED) from exc
    outcomes = [_outcome(case) for case in root.iter("test-case")]
    summary = {"passed": _count(outcomes, "passed"),
               "failed": sum(1 for o in outcomes if o["state"] == "failed"),
               "skipped": sum(1 for o in outcomes if o["state"] in _SKIPPED_RESULTS),
               "durationSeconds": float(root.get("duration") or 0)}
    return {"status": "succeeded", "label": label,
            "result": {"summary": summary, "results": [o for o in outcomes if o["state"] == "failed"]}}


def _outcome(case: ET.Element) -> dict:
    return {"fullName": case.get("fullname") or case.get("name") or "?",
            "state": (case.get("result") or "").lower(),
            "message": _message(case)}


def _message(case: ET.Element) -> str:
    node = case.find("failure/message")
    return (node.text or "").strip() if node is not None else ""


def _count(outcomes: list[dict], state: str) -> int:
    return sum(1 for outcome in outcomes if outcome["state"] == state)
