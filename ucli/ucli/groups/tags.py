"""tag / layer: list, add and remove project tags and layers (served by ucli's own bridge)."""
from __future__ import annotations

from .dsl import native_spec, pos

native_spec("tag", "list", help="project tags")
native_spec("tag", "add", [pos("name", "tagName")], help="add a tag")
native_spec("tag", "remove", [pos("name", "tagName")], help="remove a tag")

native_spec("layer", "list", help="project layers as index: name")
native_spec("layer", "add", [pos("name", "layerName")], help="add a layer")
native_spec("layer", "remove", [pos("name", "layerName")], help="remove a layer")
