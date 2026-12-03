"""Optional per-project data: `<project root>/.ucli/config.toml`. ucli works without it.

    [here.fields]                 # or plain `name = "expr"` pairs directly under [here]
    popups = "S:SomeManager.active.Count"
    [aliases]
    home = "click Btn_Home"

Here-fields are UcliPath expressions the client sends with `here` (and `click`); the agent evaluates them,
so they work unchanged on a device. Project knowledge stays data, never code in the package.
"""
from __future__ import annotations

import sys
import tomllib
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any

CONFIG_PATH = Path(".ucli") / "config.toml"


@dataclass(frozen=True)
class ProjectConfig:
    here_fields: dict[str, str] = field(default_factory=dict)
    aliases: dict[str, str] = field(default_factory=dict)


def load(root: Path | None) -> ProjectConfig:
    """A missing file is an empty config; an unreadable one prints one `warning:` line (stderr) and is empty."""
    if root is None:
        return ProjectConfig()
    path = Path(root) / CONFIG_PATH
    try:
        data = tomllib.loads(path.read_text(encoding="utf-8"))
    except FileNotFoundError:
        return ProjectConfig()
    except (OSError, UnicodeDecodeError, tomllib.TOMLDecodeError) as exc:
        reason = " ".join(str(exc).split())
        print(f"warning: ignoring {path}: {reason}", file=sys.stderr)
        return ProjectConfig()
    return ProjectConfig(_here_fields(data.get("here")), _string_pairs(data.get("aliases")))


def _here_fields(here: Any) -> dict[str, str]:
    if not isinstance(here, dict):
        return {}
    return {**_string_pairs(here), **_string_pairs(here.get("fields"))}


def _string_pairs(table: Any) -> dict[str, str]:
    if not isinstance(table, dict):
        return {}
    return {name: value for name, value in table.items() if isinstance(value, str)}
