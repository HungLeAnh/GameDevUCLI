using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEditor;
using UProfiler = UnityEngine.Profiling.Profiler;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`gfx stats-*`: the Render category's counters, the counters of a category, the Scene view draw mode, memory totals.</summary>
    internal static class RenderStatsOps
    {
        private const double Megabyte = 1024.0 * 1024.0;

        /// <summary>Render counter name -> reply key, in reply order.</summary>
        private static readonly string[,] Counters =
        {
            { "Draw Calls Count", "draw_calls" },
            { "Batches Count", "batches" },
            { "SetPass Calls Count", "set_pass_calls" },
            { "Triangles Count", "triangles" },
            { "Vertices Count", "vertices" },
            { "Dynamic Batches Count", "dynamic_batches" },
            { "Dynamic Batched Draw Calls Count", "dynamic_batched_draw_calls" },
            { "Static Batches Count", "static_batches" },
            { "Static Batched Draw Calls Count", "static_batched_draw_calls" },
            { "Instanced Batches Count", "instanced_batches" },
            { "Instanced Batched Draw Calls Count", "instanced_batched_draw_calls" },
            { "Shadow Casters Count", "shadow_casters" },
            { "Render Textures Count", "render_textures" },
            { "Render Textures Bytes", "render_textures_bytes" },
            { "Used Textures Count", "used_textures" },
            { "Used Textures Bytes", "used_textures_bytes" },
            { "Render Textures Changes Count", "render_target_changes" },
            { "Visible Skinned Meshes Count", "visible_skinned_meshes" },
        };

        /// <summary>The current value of each rendering counter (0 for one the Editor does not have).</summary>
        public static UcliToolResult Get(JObject p)
        {
            var data = new JObject();
            for (var i = 0; i < Counters.GetLength(0); i++)
            {
                using (var recorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, Counters[i, 0]))
                {
                    data[Counters[i, 1]] = recorder.Valid ? recorder.CurrentValue : 0L;
                }
            }
            return UcliToolResult.Ok(data, "Rendering stats captured.");
        }

        /// <summary>`category` (default Render) -> `{counters: [{name, category, unit}]}` sorted by name.</summary>
        public static UcliToolResult ListCounters(JObject p)
        {
            var name = ParamReader.TextOf(p, "category");
            var category = ProfilerCategory.Render;
            if (!string.IsNullOrEmpty(name) && !ProfilerCategories.TryResolve(name, out category, out var error)) return UcliToolResult.Fail(error);
            var counters = new JArray();
            foreach (var description in ProfilerCategories.Counters(category))
            {
                counters.Add(new JObject
                {
                    ["name"] = description.Name,
                    ["category"] = description.Category.Name,
                    ["unit"] = description.UnitType.ToString(),
                });
            }
            return UcliToolResult.Ok(new JObject { ["counters"] = counters }, $"Found {counters.Count} counters in category '{category.Name}'.");
        }

        /// <summary>`mode`: a DrawCameraMode name for the last active Scene view.</summary>
        public static UcliToolResult SetSceneDebug(JObject p)
        {
            var name = ParamReader.TextOf(p, "mode");
            var valid = string.Join(", ", Enum.GetNames(typeof(DrawCameraMode)).Take(20));
            if (string.IsNullOrEmpty(name)) return UcliToolResult.Fail($"'mode' parameter required. Options: {valid}");
            if (!GraphicsJson.TryEnum(name, out DrawCameraMode mode)) return UcliToolResult.Fail($"Unknown mode '{name}'. Valid: {valid}");
            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null) return UcliToolResult.Fail("No active Scene View found.");
            sceneView.cameraMode = SceneView.GetBuiltinCameraMode(mode);
            sceneView.Repaint();
            return UcliToolResult.Ok(null, $"Scene debug mode set to '{mode}'.");
        }

        /// <summary>Memory totals in megabytes, rounded to two places.</summary>
        public static UcliToolResult GetMemory(JObject p)
        {
            var data = new JObject
            {
                ["totalAllocatedMB"] = Mb(UProfiler.GetTotalAllocatedMemoryLong()),
                ["totalReservedMB"] = Mb(UProfiler.GetTotalReservedMemoryLong()),
                ["totalUnusedReservedMB"] = Mb(UProfiler.GetTotalUnusedReservedMemoryLong()),
                ["monoUsedMB"] = Mb(UProfiler.GetMonoUsedSizeLong()),
                ["monoHeapMB"] = Mb(UProfiler.GetMonoHeapSizeLong()),
                ["graphicsDriverMB"] = Mb(UProfiler.GetAllocatedMemoryForGraphicsDriver()),
            };
            return UcliToolResult.Ok(data, "Memory stats captured.");
        }

        private static JValue Mb(long bytes) => new JValue(Math.Round(bytes / Megabyte, 2));
    }
}
