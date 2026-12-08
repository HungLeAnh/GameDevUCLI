"""vfx: ParticleSystem, VFX Graph, LineRenderer and TrailRenderer, served by ucli's own bridge. The commands carry a
family prefix (particle-, vfx-, line-, trail-): `particle-play`, `vfx-set-float`; the wire type is `vfx.<command>`."""
from __future__ import annotations

from .dsl import flag, native_spec, opt, pos, search_method_opt, spec_name, target_arg


def action(command: str, args: list | None = None, *, help: str = ""):
    """One vfx command; `particle_play` is the command `particle-play` and the wire type `vfx.particle-play`."""
    return native_spec("vfx", spec_name(command), args, help=help)


_TARGET = target_arg()
_OPT_TARGET = opt("target", help="GameObject name, path or instance id")
_BY = search_method_opt()
_PARAMETER = pos("parameter", help="exposed VFX Graph parameter name")
_WITH_CHILDREN = flag("with-children", "withChildren", help="also affect child particle systems")

# particle_*: ParticleSystem.
action("particle_create", [_OPT_TARGET, _BY], help="create a ParticleSystem; extras set fields")
action("particle_get_info", [_TARGET, _BY], help="modules and main settings")
action("particle_set_main", [_TARGET, _BY], help="main module; duration=... via key=value")
action("particle_set_emission", [_TARGET, _BY], help="emission; rateOverTime=... via key=value")
action("particle_set_shape", [_TARGET, _BY], help="shape module via key=value")
action("particle_set_color_over_lifetime", [_TARGET, _BY], help="color module via key=value")
action("particle_set_size_over_lifetime", [_TARGET, _BY], help="size module via key=value")
action("particle_set_velocity_over_lifetime", [_TARGET, _BY],
            help="velocity module via key=value")
action("particle_set_noise", [_TARGET, _BY], help="noise module via key=value")
action("particle_set_renderer", [_TARGET, _BY], help="renderer module via key=value")
action("particle_enable_module", [_TARGET, _BY, pos("module"), opt("enabled", type="bool")],
            help="turn one module on or off")
for _control in ("play", "stop", "pause", "restart", "clear"):
    action(f"particle_{_control}", [_TARGET, _BY, _WITH_CHILDREN],
                help=f"{_control} the particle system")
action("particle_add_burst", [_TARGET, _BY, opt("time", type="float"),
                              opt("count", type="int")], help="add an emission burst")
action("particle_clear_bursts", [_TARGET, _BY], help="remove all bursts")

# vfx_*: VisualEffect (VFX Graph) assets and instances.
action("vfx_create_asset", [pos("name", "assetName"), opt("folder", "folderPath"),
                            opt("template"), flag("overwrite")], help="create a VFX Graph asset")
action("vfx_assign_asset", [_TARGET, _BY, pos("path", "assetPath")],
            help="assign a VFX Graph asset to a VisualEffect")
action("vfx_list_templates", [], help="VFX Graph templates")
action("vfx_list_assets", [opt("folder"), opt("search")], help="VFX Graph assets")
action("vfx_get_info", [_TARGET, _BY], help="exposed parameters and state")
for _kind in ("float", "int", "bool"):
    action(f"vfx_set_{_kind}", [_TARGET, _BY, _PARAMETER, pos("value", type=_kind)],
                help=f"set an exposed {_kind} parameter")
for _size in (2, 3, 4):
    action(f"vfx_set_vector{_size}", [_TARGET, _BY, _PARAMETER],
                help=f"set an exposed Vector{_size}; value=[...] via key=value")
action("vfx_set_color", [_TARGET, _BY, _PARAMETER], help="set an exposed color; value=[r,g,b,a]")
action("vfx_set_gradient", [_TARGET, _BY, _PARAMETER], help="set an exposed gradient")
action("vfx_set_texture", [_TARGET, _BY, _PARAMETER, opt("texture-path", "texturePath")],
            help="set an exposed texture")
action("vfx_set_mesh", [_TARGET, _BY, _PARAMETER, opt("mesh-path", "meshPath")],
            help="set an exposed mesh")
action("vfx_set_curve", [_TARGET, _BY, _PARAMETER], help="set an exposed animation curve")
action("vfx_send_event", [_TARGET, _BY, opt("event", "eventName")],
            help="send a VFX event; position/velocity via key=value")
for _control in ("play", "stop", "pause", "reinit"):
    action(f"vfx_{_control}", [_TARGET, _BY], help=f"{_control} the VisualEffect")
action("vfx_set_playback_speed", [_TARGET, _BY, pos("speed", "playRate", type="float")],
            help="playback speed")
action("vfx_set_seed", [_TARGET, _BY, pos("seed", type="int")], help="random seed")

# line_*: LineRenderer.
action("line_get_info", [_TARGET, _BY], help="line positions and widths")
action("line_set_positions", [_TARGET, _BY], help="positions=[...] via key=value")
action("line_add_position", [_TARGET, _BY], help="position=[...] via key=value")
action("line_set_position", [_TARGET, _BY, opt("index", type="int")],
            help="position=[...] via key=value")
action("line_set_width", [_TARGET, _BY], help="startWidth/endWidth via key=value")
action("line_set_color", [_TARGET, _BY], help="startColor/endColor via key=value")
action("line_set_material", [_TARGET, _BY, opt("material", "materialPath")], help="line material")
action("line_set_properties", [_TARGET, _BY], help="several line fields via key=value")
action("line_clear", [_TARGET, _BY], help="remove all positions")
action("line_create_line", [], help="create a line; start=[...] end=[...] via key=value")
action("line_create_circle", [], help="create a circle; center=[...] radius=... via key=value")
action("line_create_arc", [], help="create an arc; center=[...] radius=... via key=value")
action("line_create_bezier", [], help="create a bezier; start=[...] end=[...] via key=value")

# trail_*: TrailRenderer.
action("trail_get_info", [_TARGET, _BY], help="trail time and widths")
action("trail_set_time", [_TARGET, _BY, pos("time", type="float")], help="trail lifetime")
action("trail_set_width", [_TARGET, _BY], help="startWidth/endWidth via key=value")
action("trail_set_color", [_TARGET, _BY], help="startColor/endColor via key=value")
action("trail_set_material", [_TARGET, _BY, opt("material", "materialPath")], help="trail material")
action("trail_set_properties", [_TARGET, _BY], help="several trail fields via key=value")
action("trail_clear", [_TARGET, _BY], help="clear the trail")
action("trail_emit", [_TARGET, _BY], help="emit trail points via key=value")
