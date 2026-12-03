"""pkg: Unity Package Manager packages and scoped registries (manage_packages). `pkg status` is also what
the bridge polls for add and remove jobs."""
from __future__ import annotations

from .dsl import flag, opt, pos, tool_group

TOOL = "manage_packages"
action = tool_group("pkg", TOOL)
_PACKAGE = pos("package", help="package id, e.g. com.unity.cinemachine or a git/file URL")

action("add_package", [_PACKAGE], help="install a package")
action("remove_package", [_PACKAGE, flag("force")], help="remove a package")
action("status", [opt("job-id", "job_id", help="job id from a pending add or remove")],
            help="job state")
action("list_packages", [], help="installed packages")
action("search_packages", [pos("query")], help="search the registries")
action("get_package_info", [_PACKAGE], help="package details and versions")
action("list_registries", [], help="scoped registries")
action("add_registry", [pos("name"), pos("url"), opt("scopes", type="csv")],
            help="add a scoped registry")
action("remove_registry", [opt("name"), opt("url")], help="remove a scoped registry")
action("embed_package", [_PACKAGE], help="copy a package into Assets/")
action("resolve_packages", [], help="resolve the package manifest")
