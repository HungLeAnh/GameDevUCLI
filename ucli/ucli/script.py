"""Ucli scripts: parse a script into lines, run them in this process. Shared by `batch`, `replay` and `x`."""
from __future__ import annotations

import sys
from dataclasses import dataclass
from typing import Callable, Sequence

from . import registry, runner
from .peer import PeerError
from .context import EXIT_FAILED, Context, Result, UcliError, usage_error
from .lines import is_blank_or_comment, split_line


@dataclass
class BatchLine:
    ordinal: int            # n-th command in the script: the [n] prefix in the output
    spec: registry.Spec
    params: dict


def parse_batch_lines(script: str) -> list[BatchLine]:
    """Parse every line first so one usage error aborts before anything is sent."""
    parsed: list[BatchLine] = []
    for file_line, text in enumerate(script.splitlines(), start=1):
        if is_blank_or_comment(text):
            continue
        try:
            spec, rest = registry.resolve(split_line(text))
            parsed.append(BatchLine(len(parsed) + 1, spec, registry.parse_params(spec, rest)))
        except UcliError as exc:
            raise UcliError(f"line {file_line}: {exc}", exc.exit_code, exc.details) from exc
    return parsed


def read_script(path: str | None) -> str:
    if path is None:
        return sys.stdin.read()
    try:
        with open(path, encoding="utf-8-sig") as handle:
            return handle.read()
    except OSError as exc:
        raise usage_error(f"cannot read {path}: {exc.strerror or exc}") from exc


def run_line(ctx: Context, line: BatchLine) -> Result:
    try:
        return runner.execute(ctx, line.spec, line.params)
    except UcliError as exc:
        return Result(False, f"error: {exc}", None, exc.exit_code)
    except PeerError as exc:
        return Result(False, f"error: {exc}", None, EXIT_FAILED)


def run_each(ctx: Context, run: Sequence[BatchLine]) -> list[Result]:
    return [run_line(ctx, line) for line in run]


def singles(lines: Sequence[BatchLine]) -> list[list[BatchLine]]:
    """Every line as a run of its own: the shape `run_lines` takes when nothing is batched."""
    return [[line] for line in lines]


def run_lines(ctx: Context, runs: Sequence[Sequence[BatchLine]], stop_on_error: bool,
              render: Callable[[BatchLine, Result], str],
              execute_run: Callable[[Context, Sequence[BatchLine]], list[Result]] = run_each) -> Result:
    """Run each run through `execute_run`, render every outcome as one block, stop after the first run holding
    a failure when `stop_on_error`. The data of the result is the per-line data, in order."""
    blocks: list[str] = []
    data: list = []
    any_failed = False
    for run in runs:
        for line, outcome in zip(run, execute_run(ctx, run)):
            blocks.append(render(line, outcome))
            data.append(outcome.data)
            any_failed = any_failed or not outcome.ok
        if any_failed and stop_on_error:
            break
    return Result(not any_failed, "\n".join(blocks), data, EXIT_FAILED if any_failed else 0)
