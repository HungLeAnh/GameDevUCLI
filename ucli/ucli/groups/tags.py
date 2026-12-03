"""tag / layer: list, add and remove project tags and layers (get_tags/get_layers + manage_editor)."""
from __future__ import annotations

from .dsl import bridge_spec, pos

bridge_spec("tag", "list", "get_tags", help="project tags")
bridge_spec("tag", "add", "manage_editor", "add_tag", [pos("name", "tagName")], help="add a tag")
bridge_spec("tag", "remove", "manage_editor", "remove_tag", [pos("name", "tagName")], help="remove a tag")

bridge_spec("layer", "list", "get_layers", help="project layers as index: name")
bridge_spec("layer", "add", "manage_editor", "add_layer", [pos("name", "layerName")], help="add a layer")
bridge_spec("layer", "remove", "manage_editor", "remove_layer", [pos("name", "layerName")], help="remove a layer")
