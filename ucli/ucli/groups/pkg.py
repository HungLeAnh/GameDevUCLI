"""pkg: Unity Package Manager packages and scoped registries. `pkg status` is also what the bridge polls
for add, remove, embed, list and search jobs."""
from __future__ import annotations

from .dsl import flag, native_spec, opt, pos

_PACKAGE = pos("package", help="package id, e.g. com.unity.cinemachine or a git/file URL")

native_spec("pkg", "add-package", [_PACKAGE], help="install a package")
native_spec("pkg", "remove-package", [_PACKAGE, flag("force")], help="remove a package")
native_spec("pkg", "status", [opt("job-id", "job_id", help="job id from a pending add or remove")], help="job state")
native_spec("pkg", "list-packages", [], help="installed packages")
native_spec("pkg", "search-packages", [pos("query")], help="search the registries")
native_spec("pkg", "get-package-info", [_PACKAGE], help="package details and versions")
native_spec("pkg", "list-registries", [], help="scoped registries")
native_spec("pkg", "add-registry", [pos("name"), pos("url"), opt("scopes", type="csv")], help="add a scoped registry")
native_spec("pkg", "remove-registry", [opt("name"), opt("url")], help="remove a scoped registry")
native_spec("pkg", "embed-package", [_PACKAGE], help="copy a package into Assets/")
native_spec("pkg", "resolve-packages", [], help="resolve the package manifest")
