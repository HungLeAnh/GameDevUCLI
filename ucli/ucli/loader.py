"""Finds and imports the group module that owns a command word.

Group modules register their specs on import and are imported lazily, one group at a time. This module imports no
registry code, so the registry can load groups without an import cycle (registry -> loader -> groups -> registry).
Each slice adds its group words to GROUP_MODULES. Value = module name inside `ucli.groups`.
"""
from __future__ import annotations

import importlib

GROUPS_PACKAGE = "ucli.groups"

GROUP_MODULES: dict[str, str] = {
    "status": "core",
    "call": "core",
    "batch": "core",
    "help": "core",
    "editor": "editor",
    "tag": "tags",
    "layer": "tags",
    "menu": "menu",
    "refresh": "refresh",
    "console": "console",
    "scene": "scene",
    "go": "go",
    "comp": "comp",
    "prefab": "prefab",
    "asset": "asset",
    "script": "script",
    "test": "test",
    "exec": "exec_",
    "so": "so",
    "mat": "mat",
    "shader": "shader",
    "tex": "tex",
    "anim": "anim",
    "cam": "cam",
    "gfx": "gfx",
    "phys": "phys",
    "vfx": "vfx",
    "uitk": "uitk",
    "pb": "pb",
    "prof": "prof",
    "pkg": "pkg",
    "build": "build",
    "reflect": "reflect",
    "gen": "gen",
    "get": "reflect_ops",
    "set": "reflect_ops",
    "dump": "reflect_ops",
    "find": "reflect_ops",
    "invoke": "reflect_ops",
    "snip": "snip",
    "missing": "missing",
    "ui": "play",
    "click": "play",
    "wait-ui": "play",
    "here": "play",
    "shot": "play",
    "rec": "play",
    "replay": "replay",
    "snap": "snap",
    "diff": "snap",
    "dev": "dev",
    "refs": "offline",
    "loc": "offline",
    "elog": "offline",
    "editors": "offline",
    "open": "offline",
    "close": "offline",
    "run": "offline",
    "btest": "offline",
    "bbuild": "offline",
    "doctor": "doctor",
    "x": "meta",
    "config": "meta",
    "install-skill": "meta",
}


def load_group(word: str) -> None:
    """Import the module that owns `word`. Unknown words are left for the registry to reject."""
    module = GROUP_MODULES.get(word)
    if module:
        importlib.import_module(f"{GROUPS_PACKAGE}.{module}")


def load_all() -> None:
    for module in dict.fromkeys(GROUP_MODULES.values()):
        importlib.import_module(f"{GROUPS_PACKAGE}.{module}")
