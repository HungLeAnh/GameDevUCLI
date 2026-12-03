"""tex: generate, edit and import-configure textures (manage_texture)."""
from __future__ import annotations

from .dsl import flag, opt, pos, tool_group

TOOL = "manage_texture"
action = tool_group("tex", TOOL)
_PATH = pos("path", help="Assets/... texture path")
_SIZE = [opt("width", type="int"), opt("height", type="int")]
_PATTERN = opt("pattern", help="checkerboard|stripes|stripes_v|stripes_h|stripes_diag|dots|grid|brick")

action("create", [_PATH, *_SIZE, _PATTERN, opt("fill-color", "fillColor")],
            help="create a texture; palette=[...] via key=value")
action("create_sprite", [_PATH, *_SIZE, _PATTERN, opt("fill-color", "fillColor")],
            help="create a sprite texture")
action("modify", [_PATH], help="edit pixels; setPixels=[...] via key=value")
action("delete", [_PATH], help="delete a texture")
action("apply_pattern", [_PATH, *_SIZE, _PATTERN], help="paint a pattern onto a texture")
action("apply_gradient", [_PATH, *_SIZE, opt("gradient-type", "gradientType"),
                          opt("gradient-angle", "gradientAngle", type="float")],
            help="paint a gradient onto a texture")
action("apply_noise", [_PATH, *_SIZE, opt("noise-scale", "noiseScale", type="float"),
                       opt("octaves", type="int")], help="paint noise onto a texture")
action("set_import_settings", [_PATH, flag("as-sprite", "as_sprite")],
            help="texture import settings; import_settings.textureType=... via key=value")
