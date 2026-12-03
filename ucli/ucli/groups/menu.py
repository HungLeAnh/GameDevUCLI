"""menu: run or search Unity menu items (execute_menu_item, get_menu_items)."""
from __future__ import annotations

from .dsl import bridge_spec, flag, opt, pos

bridge_spec("menu", "run", "execute_menu_item", args=[pos("path", "menu_path", help='e.g. "Assets/Refresh"')],
            help="execute a menu item")
bridge_spec("menu", "list", "get_menu_items",
            args=[opt("search", help="substring filter"), flag("refresh", help="rebuild the menu cache")],
            help="menu item paths")
