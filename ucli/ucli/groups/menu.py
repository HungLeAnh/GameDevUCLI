"""menu: run or search Unity menu items (served by ucli's own bridge)."""
from __future__ import annotations

from .dsl import flag, native_spec, opt, pos

native_spec("menu", "run", [pos("path", "menu_path", help='e.g. "Assets/Refresh"')], help="execute a menu item")
native_spec("menu", "list", [opt("search", help="substring filter"), flag("refresh", help="rebuild the menu cache")],
            help="menu item paths")
