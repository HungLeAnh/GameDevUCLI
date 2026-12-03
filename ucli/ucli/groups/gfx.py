"""gfx: lighting bakes, post-processing volumes, renderer features, skybox, rendering stats and the
render pipeline (manage_graphics). Wire actions are prefixed bake_, volume_, feature_, pipeline_,
skybox_ and stats_; the spec words keep the prefix (`bake-start`)."""
from __future__ import annotations

from .dsl import flag, opt, pos, target_arg, tool_group

TOOL = "manage_graphics"
action = tool_group("gfx", TOOL)
_VOLUME = target_arg("volume GameObject name, path or instance id")
_EFFECT = pos("effect", help="volume effect type name, e.g. Bloom")
_FEATURE = [opt("index", type="int", help="renderer feature index"), opt("name", help="renderer feature name")]

# bake_*: lightmaps and probes.
action("bake_start", [flag("async")], help="start a lightmap bake")
action("bake_cancel", [], help="cancel the running bake")
action("bake_status", [], help="bake progress")
action("bake_clear", [], help="clear baked lighting")
action("bake_reflection_probe", [pos("target")], help="bake one reflection probe")
action("bake_get_settings", [], help="Lightmapping settings")
action("bake_set_settings", [], help="Lightmapping settings; settings={...} via key=value")
action("bake_create_light_probe_group", [opt("name"), opt("spacing", type="float"),
                                         opt("grid-size", "grid_size")],
            help="create a light probe group")
action("bake_create_reflection_probe", [opt("name"), opt("resolution", type="int"),
                                        opt("mode")], help="create a reflection probe")
action("bake_set_probe_positions", [pos("target")],
            help="set probe positions; positions=[...] via key=value")

# volume_*: post-processing volumes.
action("volume_create", [opt("name"), flag("global", "is_global"),
                         opt("weight", type="float"), opt("priority", type="float"),
                         opt("profile-path", "profile_path")],
            help="create a volume")
action("volume_add_effect", [_VOLUME, _EFFECT], help="add an override effect")
action("volume_set_effect", [_VOLUME, _EFFECT],
            help="set an effect; parameters={...} via key=value")
action("volume_remove_effect", [_VOLUME, _EFFECT], help="remove an override effect")
action("volume_get_info", [_VOLUME], help="volume settings and effects")
action("volume_set_properties", [_VOLUME, opt("weight", type="float"),
                                 opt("priority", type="float")],
            help="volume properties")
action("volume_list_effects", [_VOLUME], help="effects on a volume")
action("volume_create_profile", [pos("path", help="Assets/... .asset")],
            help="create a volume profile asset")

# feature_*: URP renderer features.
action("feature_list", [], help="renderer features")
action("feature_add", [pos("type"), opt("name"), opt("material")], help="add a renderer feature")
action("feature_remove", _FEATURE, help="remove a renderer feature")
action("feature_configure", _FEATURE, help="configure a renderer feature")
action("feature_toggle", [*_FEATURE, flag("active")], help="enable or disable a feature")
action("feature_reorder", [pos("order", type="csv", help="comma-separated indices")],
            help="reorder renderer features")

# pipeline_*, skybox_*, stats_*.
action("pipeline_get_info", [], help="render pipeline asset")
action("pipeline_set_quality", [pos("level", help="quality level index or name")],
            help="quality level")
action("pipeline_get_settings", [], help="pipeline settings")
action("pipeline_set_settings", [], help="pipeline settings; settings={...} via key=value")
action("skybox_get", [], help="active skybox material and fog")
action("skybox_set_material", [pos("material", "material_path")], help="skybox material")
action("skybox_set_properties", [], help="skybox material properties; properties={...}")
action("skybox_set_ambient", [opt("mode", "ambient_mode"), opt("intensity", type="float")],
            help="ambient lighting; colors via key=value")
action("skybox_set_fog", [opt("enabled", "fog_enabled", type="bool"), opt("mode", "fog_mode"),
                          opt("density", "fog_density", type="float"),
                          opt("start", "fog_start", type="float"),
                          opt("end", "fog_end", type="float")],
            help="fog settings")
action("skybox_set_reflection", [opt("intensity", type="float"), opt("bounces", type="int"),
                                 opt("mode", "reflection_mode"), opt("resolution", type="int"),
                                 opt("cubemap-path", "cubemap_path")],
            help="reflection source")
action("skybox_set_sun", [opt("target"), opt("name")], help="directional light used as sun")
action("stats_get", [], help="rendering statistics")
action("stats_list_counters", [opt("category")], help="profiler counters in a category")
action("stats_set_scene_debug", [pos("mode")], help="scene view debug mode")
action("stats_get_memory", [], help="rendering memory")
