using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `gfx bake-*`: lightmap bakes, the scene's lighting settings and light / reflection probes. `bake-start` starts an
    /// async bake as a pending job; the client polls `gfx.bake-status` with its job id until the bake is over. The job id
    /// is kept in SessionState, so a poll still knows it after a domain reload.
    /// </summary>
    internal static class BakeOps
    {
        public const string StatusWireType = "gfx.bake-status";
        public const double PollIntervalS = 2.0;
        private const string JobKey = "Ucli.Gfx.BakeJob";

        /// <summary>`async` (default true): a pending job polled on <see cref="StatusWireType"/>; false bakes before answering.</summary>
        public static UcliToolResult Start(JObject p)
        {
            if (Application.isPlaying) return UcliToolResult.Fail("Light baking requires Edit mode.");
            if (GraphicsJson.BoolOf(ParamReader.Token(p, "async")) == false)
            {
                Lightmapping.Bake();
                var done = new JObject { ["mode"] = "sync", ["lightmapCount"] = LightmapSettings.lightmaps.Length };
                return UcliToolResult.Ok(done, "Light bake completed (synchronous).");
            }
            if (!Lightmapping.BakeAsync()) return UcliToolResult.Fail("The light bake could not start (another bake may be running).");
            var jobId = "bake-" + Guid.NewGuid().ToString("N").Substring(0, 12);
            SessionState.SetString(JobKey, jobId);
            return UcliToolResult.Pending(jobId, StatusWireType, PollIntervalS, new JObject { ["mode"] = "async" },
                "Light bake started (async). Poll gfx bake-status for progress.");
        }

        public static UcliToolResult Cancel(JObject p)
        {
            Lightmapping.Cancel();
            return UcliToolResult.Ok(null, "Light bake cancelled.");
        }

        /// <summary>The bake state; with `job_id` (a poll of a bake job) pending while that bake still runs.</summary>
        public static UcliToolResult Status(JObject p)
        {
            var jobId = ParamReader.TextOf(p, "job_id");
            var running = Lightmapping.isRunning;
            var data = new JObject
            {
                ["isRunning"] = running,
                ["bakedGI"] = Lightmapping.bakedGI,
                ["realtimeGI"] = Lightmapping.realtimeGI,
                ["lightmapCount"] = LightmapSettings.lightmaps.Length,
            };
            if (string.IsNullOrEmpty(jobId)) return UcliToolResult.Ok(data, running ? "Light bake in progress." : "No bake running.");
            if (jobId != SessionState.GetString(JobKey, "")) return UcliToolResult.Fail($"Unknown bake job '{jobId}' (start one with gfx bake-start).");
            if (running) return UcliToolResult.Pending(jobId, StatusWireType, PollIntervalS, data, "Light bake in progress.");
            SessionState.EraseString(JobKey);
            return UcliToolResult.Ok(data, "Light bake finished.");
        }

        public static UcliToolResult Clear(JObject p)
        {
            Lightmapping.Clear();
            Lightmapping.ClearLightingDataAsset();
            return UcliToolResult.Ok(null, "Cleared all baked lighting data and lighting data asset.");
        }

        /// <summary>`target`: a GameObject with a ReflectionProbe; the cubemap goes to `Assets/Lightmaps/&lt;name&gt;_ReflectionProbe.exr`.</summary>
        public static UcliToolResult BakeReflectionProbe(JObject p)
        {
            if (Application.isPlaying) return UcliToolResult.Fail("Reflection probe baking requires Edit mode.");
            if (!TryTarget(p, out var go, out var failure)) return failure;
            var probe = go.GetComponent<ReflectionProbe>();
            if (probe == null) return UcliToolResult.Fail($"GameObject '{go.name}' does not have a ReflectionProbe component.");
            AssetPaths.EnsureFolder("Assets/Lightmaps");
            var output = $"Assets/Lightmaps/{probe.name}_ReflectionProbe.exr";
            if (!Lightmapping.BakeReflectionProbe(probe, output)) return UcliToolResult.Fail($"Failed to bake reflection probe '{probe.name}'.");
            var data = new JObject { ["probeName"] = probe.name, ["outputPath"] = output, ["instanceID"] = ObjectIds.Of(go) };
            return UcliToolResult.Ok(data, $"Baked reflection probe '{probe.name}' to '{output}'.");
        }

        /// <summary>The active scene's LightingSettings (made, unsaved, when the scene has none).</summary>
        public static UcliToolResult GetSettings(JObject p)
        {
            var settings = LightingSettingsOfScene();
            if (settings == null) return UcliToolResult.Fail("Failed to create LightingSettings. Open Window > Rendering > Lighting manually.");
            // Reply order (pinned by the goldens): the asset, the GI switches, the lightmapper and its sampling, then
            // how baking mixes and compresses, then ambient occlusion.
            var data = new JObject { ["name"] = settings.name, ["path"] = AssetDatabase.GetAssetPath(settings) };
            data.Add("bakedGI", settings.bakedGI);
            data.Add("realtimeGI", settings.realtimeGI);
            data.Add("lightmapper", settings.lightmapper.ToString());
            data.Add("lightmapResolution", new JValue(settings.lightmapResolution));
            data.Add("lightmapMaxSize", settings.lightmapMaxSize);
            data.Add("directSampleCount", settings.directSampleCount);
            data.Add("indirectSampleCount", settings.indirectSampleCount);
            data.Add("environmentSampleCount", settings.environmentSampleCount);
            data.Add("mixedBakeMode", settings.mixedBakeMode.ToString());
            data.Add("lightmapCompression", settings.lightmapCompression.ToString());
            data.Add("ao", settings.ao);
            data.Add("aoMaxDistance", new JValue(settings.aoMaxDistance));
            var bounces = BounceProperty();
            if (bounces != null) data[bounces.Name] = JsonValues.Value(bounces.GetValue(settings));
            return UcliToolResult.Ok(data, $"Lighting settings: {settings.lightmapper}, resolution {settings.lightmapResolution}.");
        }

        /// <summary>`settings` = `{name: value}`; names in camelCase or snake_case. Unknown names are listed under `failed`.</summary>
        public static UcliToolResult SetSettings(JObject p)
        {
            if (!(ParamReader.Structured(p, "settings") is JObject settings) || !settings.HasValues)
            {
                return UcliToolResult.Fail("'settings' parameter is required (dict of property name to value).");
            }
            var lighting = LightingSettingsOfScene();
            if (lighting == null) return UcliToolResult.Fail("Failed to create LightingSettings. Open Window > Rendering > Lighting manually.");
            Undo.RecordObject(lighting, "Modify Lighting Settings");
            var changed = new List<string>();
            var failed = new List<string>();
            foreach (var entry in settings.Properties())
            {
                bool ok;
                try
                {
                    ok = TrySet(lighting, entry.Name, entry.Value);
                }
                catch (Exception)
                {
                    ok = false;
                }
                (ok ? changed : failed).Add(entry.Name);
            }
            if (changed.Count == 0) return UcliToolResult.Fail($"Failed to set any settings. Invalid properties: {string.Join(", ", failed)}");
            EditorUtility.SetDirty(lighting);
            var message = $"Updated {changed.Count} lighting setting(s)" + (failed.Count > 0 ? $". Failed: {string.Join(", ", failed)}" : "");
            return UcliToolResult.Ok(new JObject { ["changed"] = JsonValues.Strings(changed), ["failed"] = JsonValues.Strings(failed) }, message);
        }

        /// <summary>`name` (Light Probes), `position` ([0,0,0]), `grid_size` ([3,2,3]), `spacing` (2).</summary>
        public static UcliToolResult CreateLightProbeGroup(JObject p)
        {
            var name = ParamReader.TextOf(p, "name") ?? "Light Probes";
            var spacing = GraphicsJson.FloatOf(p, "spacing") ?? 2f;
            var position = GraphicsJson.Vector3Of(ParamReader.Token(p, "position")) ?? Vector3.zero;
            var grid = ParamReader.Structured(p, "grid_size") as JArray;
            var size = new[] { GridAxis(grid, 0, 3), GridAxis(grid, 1, 2), GridAxis(grid, 2, 3) };

            var group = NewSceneObject<LightProbeGroup>(name, position, $"Create Light Probe Group '{name}'");
            var go = group.gameObject;
            group.probePositions = ProbeGrid.Positions(size[0], size[1], size[2], spacing);
            SceneChanges.MarkDirty(group);

            var count = group.probePositions.Length;
            var data = new JObject
            {
                ["instanceID"] = ObjectIds.Of(go),
                ["probeCount"] = count,
                ["gridSize"] = JsonValues.Ints(size),
                ["spacing"] = new JValue(spacing),
                ["position"] = JsonValues.Of(position),
            };
            return UcliToolResult.Ok(data, $"Created Light Probe Group '{name}' with {count} probes ({size[0]}x{size[1]}x{size[2]} grid, spacing {spacing}).");
        }

        /// <summary>`name`, `position`, `size` ([10,10,10]), `resolution` (256), `mode` (Baked|Realtime|Custom), `hdr` (true), `box_projection` (false).</summary>
        public static UcliToolResult CreateReflectionProbe(JObject p)
        {
            var name = ParamReader.TextOf(p, "name") ?? "Reflection Probe";
            var resolution = ParamReader.IntOf(p, "resolution") ?? 256;
            var hdr = GraphicsJson.BoolOf(ParamReader.Token(p, "hdr")) ?? true;
            var boxProjection = GraphicsJson.BoolOf(ParamReader.Token(p, "box_projection")) ?? false;
            var modeToken = ParamReader.Token(p, "mode") ?? "Baked";
            if (!GraphicsJson.TryEnum(modeToken, out ReflectionProbeMode mode))
            {
                return UcliToolResult.Fail($"Invalid mode '{modeToken}'. Valid values: Baked, Realtime, Custom.");
            }
            var position = GraphicsJson.Vector3Of(ParamReader.Token(p, "position")) ?? Vector3.zero;
            var size = GraphicsJson.Vector3Of(ParamReader.Token(p, "size")) ?? new Vector3(10f, 10f, 10f);

            var probe = NewSceneObject<ReflectionProbe>(name, position, $"Create Reflection Probe '{name}'");
            var go = probe.gameObject;
            probe.mode = mode;
            probe.resolution = resolution;
            probe.hdr = hdr;
            probe.boxProjection = boxProjection;
            probe.size = size;
            SceneChanges.MarkDirty(probe);

            var data = new JObject
            {
                ["instanceID"] = ObjectIds.Of(go),
                ["mode"] = mode.ToString(),
                ["resolution"] = resolution,
                ["hdr"] = hdr,
                ["boxProjection"] = boxProjection,
                ["size"] = JsonValues.Of(size),
                ["position"] = JsonValues.Of(position),
            };
            return UcliToolResult.Ok(data, $"Created Reflection Probe '{name}' (mode: {mode}, resolution: {resolution}, HDR: {hdr}).");
        }

        /// <summary>`target` (a GameObject with a LightProbeGroup), `positions` = `[[x,y,z], ...]`.</summary>
        public static UcliToolResult SetProbePositions(JObject p)
        {
            if (!TryTarget(p, out var go, out var failure)) return failure;
            var group = go.GetComponent<LightProbeGroup>();
            if (group == null) return UcliToolResult.Fail($"GameObject '{go.name}' does not have a LightProbeGroup component.");
            if (!(ParamReader.Structured(p, "positions") is JArray list) || list.Count == 0)
            {
                return UcliToolResult.Fail("'positions' parameter is required (array of [x,y,z] arrays).");
            }
            var positions = new Vector3[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var position = GraphicsJson.Vector3Of(list[i]);
                if (position == null) return UcliToolResult.Fail($"Position at index {i} must be an array of [x, y, z].");
                positions[i] = position.Value;
            }
            Undo.RecordObject(group, "Set Light Probe Positions");
            group.probePositions = positions;
            SceneChanges.MarkDirty(group);
            var data = new JObject { ["instanceID"] = ObjectIds.Of(go), ["probeCount"] = positions.Length };
            return UcliToolResult.Ok(data, $"Set {positions.Length} probe positions on '{go.name}'.");
        }

        private static bool TryTarget(JObject p, out GameObject go, out UcliToolResult failure)
        {
            go = null;
            failure = null;
            var target = ParamReader.TextOf(p, "target");
            if (string.IsNullOrEmpty(target))
            {
                failure = UcliToolResult.Fail("'target' parameter is required (name, path or instance ID of a GameObject).");
                return false;
            }
            go = TargetResolver.FindTarget(target, null);
            if (go == null) failure = UcliToolResult.Fail($"GameObject '{target}' not found.");
            return go != null;
        }

        private static int GridAxis(JArray grid, int axis, int fallback) =>
            grid != null && grid.Count > axis ? GraphicsJson.IntOf(grid[axis]) ?? fallback : fallback;

        /// <summary>The active scene's lighting settings; when it has none, a new (unsaved) one is given to the scene.</summary>
        private static LightingSettings LightingSettingsOfScene()
        {
            try
            {
                if (Lightmapping.TryGetLightingSettings(out var existing) && existing != null) return existing;
            }
            catch (Exception)
            {
                // no settings yet: make them below
            }
            try
            {
                Lightmapping.lightingSettings = new LightingSettings { name = "LightingSettings" };
                return Lightmapping.lightingSettings;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The bounce count's property: `bounceCount` where Unity has it, else `maxBounces`.</summary>
        private static PropertyInfo BounceProperty() =>
            typeof(LightingSettings).GetProperty("bounceCount", BindingFlags.Public | BindingFlags.Instance)
            ?? typeof(LightingSettings).GetProperty("maxBounces", BindingFlags.Public | BindingFlags.Instance);

        private static bool TrySet(LightingSettings settings, string name, JToken value)
        {
            switch (name.Replace("_", "").ToLowerInvariant())
            {
                case "bakedgi":
                    return Assign(GraphicsJson.BoolOf(value), v => settings.bakedGI = v);
                case "realtimegi":
                    return Assign(GraphicsJson.BoolOf(value), v => settings.realtimeGI = v);
                case "lightmapper":
                    if (!GraphicsJson.TryEnum(value, out LightingSettings.Lightmapper lightmapper)) return false;
                    settings.lightmapper = lightmapper;
                    return true;
                case "lightmapresolution":
                    return Assign(GraphicsJson.FloatOf(value), v => settings.lightmapResolution = v);
                case "lightmapmaxsize":
                    return Assign(GraphicsJson.IntOf(value), v => settings.lightmapMaxSize = v);
                case "directsamplecount":
                    return Assign(GraphicsJson.IntOf(value), v => settings.directSampleCount = v);
                case "indirectsamplecount":
                    return Assign(GraphicsJson.IntOf(value), v => settings.indirectSampleCount = v);
                case "environmentsamplecount":
                    return Assign(GraphicsJson.IntOf(value), v => settings.environmentSampleCount = v);
                case "bouncecount":
                case "maxbounces":
                    var bounces = BounceProperty();
                    var count = GraphicsJson.IntOf(value);
                    if (bounces == null || !bounces.CanWrite || count == null) return false;
                    bounces.SetValue(settings, count.Value);
                    return true;
                case "mixedbakemode":
                    if (!GraphicsJson.TryEnum(value, out MixedLightingMode mixed)) return false;
                    settings.mixedBakeMode = mixed;
                    return true;
                case "lightmapcompression":
                case "compresslightmaps":
                    return TrySetCompression(settings, value);
                case "ao":
                    return Assign(GraphicsJson.BoolOf(value), v => settings.ao = v);
                case "aomaxdistance":
                    return Assign(GraphicsJson.FloatOf(value), v => settings.aoMaxDistance = v);
                default:
                    return false;
            }
        }

        /// <summary>A compression name, a number, or true / false (NormalQuality / None).</summary>
        private static bool TrySetCompression(LightingSettings settings, JToken value)
        {
            var text = value?.ToString() ?? "";
            if (bool.TryParse(text, out var on))
            {
                settings.lightmapCompression = on ? LightmapCompression.NormalQuality : LightmapCompression.None;
                return true;
            }
            if (!GraphicsJson.TryEnum(value, out LightmapCompression named)) return false;
            settings.lightmapCompression = named;
            return true;
        }

        private static bool Assign<T>(T? value, Action<T> set) where T : struct
        {
            if (value == null) return false;
            set(value.Value);
            return true;
        }

        /// <summary>A new scene GameObject that carries a <typeparamref name="T"/>, placed and registered for undo as one step.</summary>
        private static T NewSceneObject<T>(string name, Vector3 position, string undoLabel) where T : Component
        {
            var holder = new GameObject(name, typeof(T));
            holder.transform.position = position;
            Undo.RegisterCreatedObjectUndo(holder, undoLabel);
            return holder.GetComponent<T>();
        }
    }
}
