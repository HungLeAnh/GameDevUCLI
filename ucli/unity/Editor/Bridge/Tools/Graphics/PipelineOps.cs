using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `gfx pipeline-get-info|pipeline-set-quality|pipeline-get-settings|pipeline-set-settings`: the active pipeline, the
    /// quality levels, and the settings of the pipeline asset (public properties first, its serialized fields after).
    /// </summary>
    internal static class PipelineOps
    {
        /// <summary>The pipeline asset properties `pipeline-get-info` shows.</summary>
        private static readonly string[] InfoProperties =
        {
            "renderScale", "supportsHDR", "msaaSampleCount", "shadowDistance", "shadowCascadeCount", "maxAdditionalLightsCount",
            "supportsSoftShadows", "colorGradingMode",
        };

        /// <summary>The pipeline asset properties `pipeline-get-settings` shows.</summary>
        private static readonly string[] SettingsProperties =
        {
            "renderScale", "supportsHDR", "msaaSampleCount", "shadowDistance", "shadowCascadeCount", "mainLightShadowmapResolution",
            "additionalLightsShadowmapResolution", "maxAdditionalLightsCount", "supportsSoftShadows", "colorGradingMode",
            "colorGradingLutSize",
        };

        /// <summary>
        /// The serialized fields `pipeline-get-settings` adds under `_serialized` (those the asset has). MCP's list, kept for
        /// `--json` parity: URP 12+ names the last two `m_RequireOpaqueTexture` / `m_RequireDepthTexture`, so they are absent
        /// there (the dailycooking golden has neither); `supportsCameraOpaqueTexture` / `supportsCameraDepthTexture` set them.
        /// </summary>
        private static readonly string[] SerializedFields =
        {
            "m_DefaultRendererIndex", "m_MainLightRenderingMode", "m_AdditionalLightsRenderingMode", "m_SupportsOpaqueTexture",
            "m_SupportsDepthTexture",
        };

        /// <summary>
        /// Settings whose serialized field is not `m_` + the name: URP public getters with internal setters, written here
        /// when the reflection write is refused.
        /// </summary>
        private static readonly Dictionary<string, string> FieldAliases = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["supportsSoftShadows"] = "m_SoftShadowsSupported",
            ["supportsCameraDepthTexture"] = "m_RequireDepthTexture",
            ["supportsCameraOpaqueTexture"] = "m_RequireOpaqueTexture",
        };

        public static UcliToolResult GetInfo(JObject p)
        {
            var kind = RenderPipelines.Active;
            var asset = GraphicsSettings.currentRenderPipeline;
            var level = QualitySettings.GetQualityLevel();
            var names = QualitySettings.names;
            var levelName = level < names.Length ? names[level] : "Unknown";
            var data = new JObject
            {
                ["pipeline"] = kind.ToString(),
                ["pipelineName"] = RenderPipelines.DisplayName(kind),
                ["qualityLevel"] = level,
                ["qualityLevelName"] = levelName,
                ["qualityLevels"] = JsonValues.Strings(names),
                ["colorSpace"] = QualitySettings.activeColorSpace.ToString(),
                ["hasVolumeSystem"] = VolumeApi.Available,
            };
            if (asset != null)
            {
                data["pipelineAsset"] = asset.name;
                data["pipelineAssetPath"] = AssetDatabase.GetAssetPath(asset);
                data["pipelineAssetType"] = asset.GetType().Name;
                var settings = ReadProperties(asset, InfoProperties);
                if (settings.Count > 0) data["settings"] = settings;
            }
            return UcliToolResult.Ok(data, $"Pipeline: {RenderPipelines.DisplayName(kind)}, Quality: {(level < names.Length ? names[level] : "?")}");
        }

        /// <summary>`level` = a quality level's index or name (any case).</summary>
        public static UcliToolResult SetQuality(JObject p)
        {
            var names = QualitySettings.names;
            var token = ParamReader.Token(p, "level");
            if (token == null) return UcliToolResult.Fail($"'level' parameter required. Available: {string.Join(", ", names)}");
            var index = IndexOfLevel(token, names);
            if (index < 0 || index >= names.Length)
            {
                return UcliToolResult.Fail($"Invalid quality level '{token}'. Available: {string.Join(", ", names)} (0-{names.Length - 1})");
            }
            QualitySettings.SetQualityLevel(index, true);
            var data = new JObject { ["level"] = index, ["name"] = names[index], ["allLevels"] = JsonValues.Strings(names) };
            return UcliToolResult.Ok(data, $"Quality level set to '{names[index]}' (index {index}).");
        }

        public static UcliToolResult GetSettings(JObject p)
        {
            var asset = GraphicsSettings.currentRenderPipeline;
            if (asset == null) return UcliToolResult.Fail("No render pipeline asset found (Built-in pipeline has no asset).");
            var settings = ReadProperties(asset, SettingsProperties);
            var serialized = new JObject();
            using (var so = new SerializedObject(asset))
            {
                foreach (var field in SerializedFields)
                {
                    var property = so.FindProperty(field);
                    if (property != null) serialized[field] = SerializedFieldValues.Read(property);
                }
            }
            if (serialized.Count > 0) settings["_serialized"] = serialized;
            var data = new JObject
            {
                ["assetName"] = asset.name,
                ["assetPath"] = AssetDatabase.GetAssetPath(asset),
                ["assetType"] = asset.GetType().Name,
                ["settings"] = settings,
            };
            return UcliToolResult.Ok(data, $"Pipeline settings for '{asset.name}'.");
        }

        /// <summary>
        /// `settings` = `{name: value}`. A name is a writable public property of the pipeline asset, else a
        /// serialized field (`m_` + the name with its first letter upper-cased, the name itself, or a known alias such as
        /// `supportsSoftShadows` -> `m_SoftShadowsSupported`). The asset is saved.
        /// </summary>
        public static UcliToolResult SetSettings(JObject p)
        {
            if (!(ParamReader.Structured(p, "settings") is JObject settings)) return UcliToolResult.Fail("'settings' dict is required.");
            var asset = GraphicsSettings.currentRenderPipeline;
            if (asset == null) return UcliToolResult.Fail("No render pipeline asset found (Built-in pipeline has no asset).");
            var outcome = Apply(asset, settings);
            var changed = outcome.Where(pair => pair.Value).Select(pair => pair.Key).ToList();
            var failed = outcome.Where(pair => !pair.Value).Select(pair => pair.Key).ToList();
            var message = $"Updated {changed.Count} pipeline setting(s)" + (failed.Count > 0 ? $". Failed: {string.Join(", ", failed)}" : "");
            return UcliToolResult.Ok(new JObject { ["changed"] = JsonValues.Strings(changed), ["failed"] = JsonValues.Strings(failed) }, message);
        }

        /// <summary>
        /// Writes each setting, then saves the asset; each name -> whether it was set, in the order given. Property writes
        /// go first: a SerializedObject made before them would write its older copy of those fields back when applied.
        /// </summary>
        internal static List<KeyValuePair<string, bool>> Apply(UnityEngine.Object asset, JObject settings)
        {
            Undo.RecordObject(asset, "Set Pipeline Settings");
            var set = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var entry in settings.Properties())
            {
                if (TrySetProperty(asset, entry.Name, entry.Value)) set[entry.Name] = true;
            }
            using (var so = new SerializedObject(asset))
            {
                foreach (var entry in settings.Properties())
                {
                    if (!set.ContainsKey(entry.Name)) set[entry.Name] = TrySetSerialized(so, entry.Name, entry.Value);
                }
                so.ApplyModifiedProperties();
            }
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            return settings.Properties().Select(entry => new KeyValuePair<string, bool>(entry.Name, set[entry.Name])).ToList();
        }

        private static int IndexOfLevel(JToken token, string[] names)
        {
            if (token.Type == JTokenType.Integer) return (int)token;
            var text = token.ToString().Trim();
            var byName = Array.FindIndex(names, name => string.Equals(name, text, StringComparison.OrdinalIgnoreCase));
            if (byName >= 0) return byName;
            return int.TryParse(text, out var index) ? index : -1;
        }

        private static JObject ReadProperties(object source, IEnumerable<string> names)
        {
            var values = new JObject();
            foreach (var name in names)
            {
                var property = source.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (property == null || !property.CanRead) continue;
                try
                {
                    values[name] = JsonValues.Value(property.GetValue(source));
                }
                catch (Exception)
                {
                    // a property the asset cannot answer right now is left out
                }
            }
            return values;
        }

        private static bool TrySetProperty(object target, string name, JToken value)
        {
            var property = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property == null || !property.CanWrite) return false;
            try
            {
                var converted = ConvertTo(value, property.PropertyType);
                if (converted == null && property.PropertyType.IsValueType) return false;
                property.SetValue(target, converted);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TrySetSerialized(SerializedObject so, string name, JToken value)
        {
            var path = name.StartsWith("m_", StringComparison.Ordinal) ? name : "m_" + char.ToUpperInvariant(name[0]) + name.Substring(1);
            var property = so.FindProperty(path)
                           ?? (path != name ? so.FindProperty(name) : null)
                           ?? (FieldAliases.TryGetValue(name, out var alias) ? so.FindProperty(alias) : null);
            return property != null && SerializedFieldValues.TryWrite(property, value);
        }

        /// <summary>A JSON value as a property's type: bool, int, float, string or an enum (name or number); else Newtonsoft's conversion.</summary>
        internal static object ConvertTo(JToken value, Type type)
        {
            if (type == typeof(bool)) return GraphicsJson.BoolOf(value);
            if (type == typeof(int)) return GraphicsJson.IntOf(value);
            if (type == typeof(float)) return GraphicsJson.FloatOf(value);
            if (type == typeof(string)) return value?.ToString();
            if (type.IsEnum)
            {
                var text = value?.ToString() ?? "";
                foreach (var name in Enum.GetNames(type))
                {
                    if (string.Equals(name, text, StringComparison.OrdinalIgnoreCase)) return Enum.Parse(type, name);
                }
                return int.TryParse(text, out var number) ? Enum.ToObject(type, number) : null;
            }
            return value?.ToObject(type);
        }
    }
}
