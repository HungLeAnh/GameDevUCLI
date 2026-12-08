"""gfx: lighting bakes, post-processing volumes, renderer features, skybox, rendering stats and the
render pipeline. Command words carry their family prefix (bake-, volume-, feature-, pipeline-, skybox-,
stats-). Volume and renderer-feature commands need URP or HDRP; the bridge answers `not supported on
<pipeline>` elsewhere. `bake-start` is a pending job polled with `gfx.bake-status`."""
from __future__ import annotations

from .dsl import flag, native_spec, opt, pos, target_arg

_VOLUME = target_arg("volume GameObject name, path or instance id")
_EFFECT = pos("effect", help="volume effect type name, e.g. Bloom")
_FEATURE = [opt("index", type="int", help="renderer feature index"), opt("name", help="renderer feature name")]

# bake-*: lightmaps and probes.
native_spec("gfx", "bake-start", [flag("async")], help="start a lightmap bake")
native_spec("gfx", "bake-cancel", [], help="cancel the running bake")
native_spec("gfx", "bake-status", [], help="bake progress")
native_spec("gfx", "bake-clear", [], help="clear baked lighting")
native_spec("gfx", "bake-reflection-probe", [pos("target")], help="bake one reflection probe")
native_spec("gfx", "bake-get-settings", [], help="Lightmapping settings")
native_spec("gfx", "bake-set-settings", [], help="Lightmapping settings; settings={...} via key=value")
native_spec("gfx", "bake-create-light-probe-group",
            [opt("name"), opt("spacing", type="float"), opt("grid-size", "grid_size")],
            help="create a light probe group")
native_spec("gfx", "bake-create-reflection-probe", [opt("name"), opt("resolution", type="int"), opt("mode")],
            help="create a reflection probe")
native_spec("gfx", "bake-set-probe-positions", [pos("target")],
            help="set probe positions; positions=[...] via key=value")

# volume-*: post-processing volumes.
native_spec("gfx", "volume-create",
            [opt("name"), flag("global", "is_global"), opt("weight", type="float"), opt("priority", type="float"),
             opt("profile-path", "profile_path")],
            help="create a volume")
native_spec("gfx", "volume-add-effect", [_VOLUME, _EFFECT], help="add an override effect")
native_spec("gfx", "volume-set-effect", [_VOLUME, _EFFECT], help="set an effect; parameters={...} via key=value")
native_spec("gfx", "volume-remove-effect", [_VOLUME, _EFFECT], help="remove an override effect")
native_spec("gfx", "volume-get-info", [_VOLUME], help="volume settings and effects")
native_spec("gfx", "volume-set-properties", [_VOLUME, opt("weight", type="float"), opt("priority", type="float")],
            help="volume properties")
native_spec("gfx", "volume-list-effects", [_VOLUME], help="effects on a volume")
native_spec("gfx", "volume-create-profile", [pos("path", help="Assets/... .asset")],
            help="create a volume profile asset")

# feature-*: URP renderer features.
native_spec("gfx", "feature-list", [], help="renderer features")
native_spec("gfx", "feature-add", [pos("type"), opt("name"), opt("material")], help="add a renderer feature")
native_spec("gfx", "feature-remove", _FEATURE, help="remove a renderer feature")
native_spec("gfx", "feature-configure", _FEATURE, help="configure a renderer feature")
native_spec("gfx", "feature-toggle", [*_FEATURE, flag("active")], help="enable or disable a feature")
native_spec("gfx", "feature-reorder", [pos("order", type="csv", help="comma-separated indices")],
            help="reorder renderer features")

# pipeline-*, skybox-*, stats-*.
native_spec("gfx", "pipeline-get-info", [], help="render pipeline asset")
native_spec("gfx", "pipeline-set-quality", [pos("level", help="quality level index or name")], help="quality level")
native_spec("gfx", "pipeline-get-settings", [], help="pipeline settings")
native_spec("gfx", "pipeline-set-settings", [], help="pipeline settings; settings={...} via key=value")
native_spec("gfx", "skybox-get", [], help="active skybox material and fog")
native_spec("gfx", "skybox-set-material", [pos("material", "material_path")], help="skybox material")
native_spec("gfx", "skybox-set-properties", [], help="skybox material properties; properties={...}")
native_spec("gfx", "skybox-set-ambient", [opt("mode", "ambient_mode"), opt("intensity", type="float")],
            help="ambient lighting; colors via key=value")
native_spec("gfx", "skybox-set-fog",
            [opt("enabled", "fog_enabled", type="bool"), opt("mode", "fog_mode"),
             opt("density", "fog_density", type="float"), opt("start", "fog_start", type="float"),
             opt("end", "fog_end", type="float")],
            help="fog settings")
native_spec("gfx", "skybox-set-reflection",
            [opt("intensity", type="float"), opt("bounces", type="int"), opt("mode", "reflection_mode"),
             opt("resolution", type="int"), opt("cubemap-path", "cubemap_path")],
            help="reflection source")
native_spec("gfx", "skybox-set-sun", [opt("target"), opt("name")], help="directional light used as sun")
native_spec("gfx", "stats-get", [], help="rendering statistics")
native_spec("gfx", "stats-list-counters", [opt("category")], help="profiler counters in a category")
native_spec("gfx", "stats-set-scene-debug", [pos("mode")], help="scene view debug mode")
native_spec("gfx", "stats-get-memory", [], help="rendering memory")
