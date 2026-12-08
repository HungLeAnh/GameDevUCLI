"""Group modules register their specs on import. They are imported lazily, one group at a time (see ucli/loader.py).

`GROUP_MODULES`, `load_group` and `load_all` live in `ucli.loader`; they are re-exported here for the callers that
import them from the package.
"""
from __future__ import annotations

from ..loader import GROUP_MODULES, load_all, load_group

__all__ = ["GROUP_MODULES", "load_all", "load_group"]
