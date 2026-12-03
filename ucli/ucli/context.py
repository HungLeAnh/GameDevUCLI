"""Shared value types: the per-invocation Context, a command Result, and the user-facing UcliError."""
from __future__ import annotations

from dataclasses import dataclass
from pathlib import Path
from typing import Any, Literal

EXIT_OK = 0
EXIT_FAILED = 1
EXIT_USAGE = 2
EXIT_UNREACHABLE = 3
EXIT_TIMEOUT = 4
EXIT_TESTS_FAILED = 5
EXIT_COMPILE_ERRORS = 6

DEFAULT_TIMEOUT_SECONDS = 60.0
ERROR_DETAIL_LINES = 5  # tool-failure payload lines shown under an error


class UcliError(Exception):
    """An expected failure: printed as `error: <message>` (+ detail lines) and mapped to an exit code."""

    def __init__(self, message: str, exit_code: int = EXIT_FAILED, details: list[str] | None = None,
                 data: Any = None):
        super().__init__(message)
        self.exit_code = exit_code
        self.details = details or []
        self.data = data  # the failing tool's payload, when there was one


def usage_error(message: str) -> UcliError:
    return UcliError(message, EXIT_USAGE)


@dataclass
class Context:
    project_root: Path | None = None
    port: int | None = None
    target: Literal["editor", "device"] = "editor"
    device_serial: str | None = None
    json: bool = False
    max_chars: int | None = None
    fields: list[str] | None = None
    limit: int | None = None
    timeout: float = DEFAULT_TIMEOUT_SECONDS
    timeout_explicit: bool = False  # --timeout was given, so a spec's default_timeout must not override it
    quiet: bool = False
    verbose: bool = False


@dataclass
class Result:
    ok: bool
    text: str
    data: Any = None
    exit_code: int = EXIT_OK
