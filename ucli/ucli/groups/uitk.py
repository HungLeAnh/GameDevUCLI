"""uitk: UI Toolkit documents, panel settings and stylesheets. Named `uitk` so it does not clash with the
agent's `ui` group."""
from __future__ import annotations

from .dsl import flag, native_spec, opt, pos, target_arg

_PATH = pos("path", help="Assets/... UI asset path")
_TARGET = target_arg()
_CONTENTS = "contents=... via key=value"

native_spec("uitk", "create", [_PATH], help=f"create a UXML/USS file; {_CONTENTS}")
native_spec("uitk", "read", [_PATH], help="read a UXML/USS file")
native_spec("uitk", "update", [_PATH], help=f"overwrite a UXML/USS file; {_CONTENTS}")
native_spec("uitk", "delete", [_PATH], help="delete a UI asset")
native_spec("uitk", "list", [opt("path", help="folder scope"), opt("filter-type", "filter_type"),
                             opt("page-size", "page_size", type="int"),
                             opt("page-number", "page_number", type="int")], help="UI assets")
native_spec("uitk", "attach-ui-document", [_TARGET, pos("source", "source_asset", help="UXML path"),
                                           opt("panel-settings", "panel_settings"),
                                           opt("sort-order", "sort_order", type="int")],
            help="attach a UIDocument to a GameObject")
native_spec("uitk", "detach-ui-document", [_TARGET], help="remove the UIDocument")
native_spec("uitk", "create-panel-settings", [_PATH, opt("scale-mode", "scale_mode"),
                                              opt("reference-resolution", "reference_resolution")],
            help="create PanelSettings; settings={...} via key=value")
native_spec("uitk", "update-panel-settings", [_PATH], help="update PanelSettings; settings={...} via key=value")
native_spec("uitk", "get-visual-tree", [_TARGET, opt("max-depth", "max_depth", type="int")],
            help="visual element tree of a UIDocument")
native_spec("uitk", "render-ui", [opt("target"), opt("path"), opt("width", type="int"),
                                  opt("height", type="int"), flag("include-image", "include_image")],
            help="render a UI to an image")
native_spec("uitk", "link-stylesheet", [_PATH, pos("stylesheet", help="USS path")],
            help="link a stylesheet to a UXML file")
native_spec("uitk", "modify-visual-element",
            [_TARGET, opt("element-name", "element_name"), opt("text"), opt("tooltip"),
             opt("add-classes", "add_classes", type="csv"), opt("remove-classes", "remove_classes", type="csv"),
             opt("enabled", type="bool"), opt("visible", type="bool")],
            help="change a visual element; style={...} via key=value")
