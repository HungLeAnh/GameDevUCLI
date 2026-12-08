namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `gfx.*` wire types. `bake-start` is a pending job polled on `gfx.bake-status`.</summary>
    internal static class GraphicsTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.RegisterPending("gfx.bake-start", BakeOps.Start, "async");
            table.Register("gfx.bake-cancel", BakeOps.Cancel);
            table.RegisterPending(BakeOps.StatusWireType, BakeOps.Status, "job_id");
            table.Register("gfx.bake-clear", BakeOps.Clear);
            table.Register("gfx.bake-reflection-probe", BakeOps.BakeReflectionProbe, "target");
            table.Register("gfx.bake-get-settings", BakeOps.GetSettings);
            table.Register("gfx.bake-set-settings", BakeOps.SetSettings, "settings");
            table.Register("gfx.bake-create-light-probe-group", BakeOps.CreateLightProbeGroup, "name", "spacing", "grid_size", "position");
            table.Register("gfx.bake-create-reflection-probe", BakeOps.CreateReflectionProbe, "name", "resolution", "mode", "position", "size", "hdr", "box_projection");
            table.Register("gfx.bake-set-probe-positions", BakeOps.SetProbePositions, "target", "positions");

            table.Register("gfx.volume-create", VolumeOps.Create, "name", "is_global", "weight", "priority", "profile_path", "effects");
            table.Register("gfx.volume-add-effect", VolumeOps.AddEffect, "target", "effect");
            table.Register("gfx.volume-set-effect", VolumeOps.SetEffect, "target", "effect", "parameters");
            table.Register("gfx.volume-remove-effect", VolumeOps.RemoveEffect, "target", "effect");
            table.Register("gfx.volume-get-info", VolumeOps.GetInfo, "target");
            table.Register("gfx.volume-set-properties", VolumeOps.SetProperties, "target", "weight", "priority", "is_global", "blend_distance", "properties");
            table.Register("gfx.volume-list-effects", VolumeOps.ListEffects, "target");
            table.Register("gfx.volume-create-profile", VolumeOps.CreateProfile, "path");

            table.Register("gfx.feature-list", RendererFeatureOps.List, "renderer_index");
            table.Register("gfx.feature-add", RendererFeatureOps.Add, "type", "name", "material", "properties", "renderer_index");
            table.Register("gfx.feature-remove", RendererFeatureOps.Remove, "index", "name", "renderer_index");
            table.Register("gfx.feature-configure", RendererFeatureOps.Configure, "index", "name", "properties", "settings", "renderer_index");
            table.Register("gfx.feature-toggle", RendererFeatureOps.Toggle, "index", "name", "active", "renderer_index");
            table.Register("gfx.feature-reorder", RendererFeatureOps.Reorder, "order", "renderer_index");

            table.Register("gfx.pipeline-get-info", PipelineOps.GetInfo);
            table.Register("gfx.pipeline-set-quality", PipelineOps.SetQuality, "level");
            table.Register("gfx.pipeline-get-settings", PipelineOps.GetSettings);
            table.Register("gfx.pipeline-set-settings", PipelineOps.SetSettings, "settings");

            table.Register("gfx.skybox-get", SkyboxOps.Get);
            table.Register("gfx.skybox-set-material", SkyboxOps.SetMaterial, "material_path", "material", "path");
            table.Register("gfx.skybox-set-properties", SkyboxOps.SetProperties, "properties", "parameters");
            table.Register("gfx.skybox-set-ambient", SkyboxOps.SetAmbient, "ambient_mode", "mode", "intensity", "color", "sky_color", "equator_color", "ground_color");
            table.Register("gfx.skybox-set-fog", SkyboxOps.SetFog, "fog_enabled", "enabled", "fog_mode", "mode", "fog_color", "color", "fog_density", "density",
                "fog_start", "start", "fog_end", "end");
            table.Register("gfx.skybox-set-reflection", SkyboxOps.SetReflection, "intensity", "bounces", "reflection_mode", "mode", "resolution", "cubemap_path", "path");
            table.Register("gfx.skybox-set-sun", SkyboxOps.SetSun, "target", "name");

            table.Register("gfx.stats-get", RenderStatsOps.Get);
            table.Register("gfx.stats-list-counters", RenderStatsOps.ListCounters, "category");
            table.Register("gfx.stats-set-scene-debug", RenderStatsOps.SetSceneDebug, "mode");
            table.Register("gfx.stats-get-memory", RenderStatsOps.GetMemory);
        }
    }
}
