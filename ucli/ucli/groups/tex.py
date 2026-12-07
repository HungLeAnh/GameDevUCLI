"""tex: generate, edit and import-configure textures."""
from __future__ import annotations

from .dsl import flag, native_spec, opt, pos

_PATH = pos("path", help="Assets/... texture path")
_SIZE = [opt("width", type="int"), opt("height", type="int")]
_PATTERN = opt("pattern", help="checkerboard|stripes|stripes_v|stripes_h|stripes_diag|dots|grid|brick")

native_spec("tex", "create", [_PATH, *_SIZE, _PATTERN, opt("fill-color", "fillColor")],
            help="create a texture; palette=[...] via key=value")
native_spec("tex", "create-sprite", [_PATH, *_SIZE, _PATTERN, opt("fill-color", "fillColor")],
            help="create a sprite texture")
native_spec("tex", "modify", [_PATH], help="edit pixels; setPixels=[...] via key=value")
native_spec("tex", "delete", [_PATH], help="delete a texture")
native_spec("tex", "apply-pattern", [_PATH, *_SIZE, _PATTERN], help="paint a pattern onto a texture")
native_spec("tex", "apply-gradient", [_PATH, *_SIZE, opt("gradient-type", "gradientType"),
                                      opt("gradient-angle", "gradientAngle", type="float")],
            help="paint a gradient onto a texture")
native_spec("tex", "apply-noise", [_PATH, *_SIZE, opt("noise-scale", "noiseScale", type="float"),
                                   opt("octaves", type="int")], help="paint noise onto a texture")
native_spec("tex", "set-import-settings", [_PATH, flag("as-sprite", "as_sprite")],
            help="texture import settings; import_settings.textureType=... via key=value")
