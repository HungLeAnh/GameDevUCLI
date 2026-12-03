"""uitk: UI Toolkit documents, panel settings and stylesheets (manage_ui). Named `uitk` so it does not
clash with the agent's `ui` group."""
from __future__ import annotations

from .dsl import flag, opt, pos, target_arg, tool_group

TOOL = "manage_ui"
action = tool_group("uitk", TOOL)
_PATH = pos("path", help="Assets/... UI asset path")
_TARGET = target_arg()
_CONTENTS = "contents=... via key=value"

action("create", [_PATH], help=f"create a UXML/USS file; {_CONTENTS}")
action("read", [_PATH], help="read a UXML/USS file")
action("update", [_PATH], help=f"overwrite a UXML/USS file; {_CONTENTS}")
action("delete", [_PATH], help="delete a UI asset")
action("list", [opt("path", help="folder scope"), opt("filter-type", "filter_type"),
                opt("page-size", "page_size", type="int"),
                opt("page-number", "page_number", type="int")], help="UI assets")
action("attach_ui_document", [_TARGET, pos("source", "source_asset", help="UXML path"),
                              opt("panel-settings", "panel_settings"),
                              opt("sort-order", "sort_order", type="int")],
            help="attach a UIDocument to a GameObject")
action("detach_ui_document", [_TARGET], help="remove the UIDocument")
action("create_panel_settings", [_PATH, opt("scale-mode", "scale_mode"),
                                 opt("reference-resolution", "reference_resolution")],
            help="create PanelSettings; settings={...} via key=value")
action("update_panel_settings", [_PATH], help="update PanelSettings; settings={...} via key=value")
action("get_visual_tree", [_TARGET, opt("max-depth", "max_depth", type="int")],
            help="visual element tree of a UIDocument")
action("render_ui", [opt("target"), opt("path"), opt("width", type="int"),
                     opt("height", type="int"), flag("include-image", "include_image")],
            help="render a UI to an image")
action("link_stylesheet", [_PATH, pos("stylesheet", help="USS path")],
            help="link a stylesheet to a UXML file")
action("modify_visual_element", [_TARGET, opt("element-name", "element_name"), opt("text"),
                                 opt("tooltip"), opt("add-classes", "add_classes", type="csv"),
                                 opt("remove-classes", "remove_classes", type="csv"),
                                 opt("enabled", type="bool"), opt("visible", type="bool")],
            help="change a visual element; style={...} via key=value")
