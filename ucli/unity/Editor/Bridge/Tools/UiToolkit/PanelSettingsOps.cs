using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`uitk create-panel-settings|update-panel-settings`: PanelSettings assets and the recognised settings keys.</summary>
    internal static class PanelSettingsOps
    {
        public const string DefaultAssetPath = "Assets/UI/DefaultPanelSettings.asset";
        private const string AssetExtension = ".asset";

        /// <summary>`path`, optional `settings` map (or the older `scale_mode` / `reference_resolution`) -> `{path, applied}`.</summary>
        public static UcliToolResult Create(JObject p)
        {
            if (!TryPath(p, out var path, out var failure)) return failure;
            if (AssetDatabase.LoadAssetAtPath<PanelSettings>(path) != null) return UcliToolResult.Fail($"PanelSettings already exists at {path}");
            var settings = NewAsset(path);
            if (settings == null) return UcliToolResult.Fail("Failed to create PanelSettings asset.");
            var applied = new List<string>();
            if (ParamReader.Structured(p, "settings") is JObject map)
            {
                Apply(settings, map, applied);
            }
            else
            {
                var scaleMode = ParamReader.TextOf(p, "scale_mode");
                if (!string.IsNullOrEmpty(scaleMode) && Enum.TryParse<PanelScaleMode>(scaleMode, true, out var mode))
                {
                    settings.scaleMode = mode;
                    applied.Add("scaleMode");
                }
                if (ParamReader.Structured(p, "reference_resolution") is JObject resolution)
                {
                    settings.referenceResolution = new Vector2Int(IntIn(resolution, "width", 1920), IntIn(resolution, "height", 1080));
                    applied.Add("referenceResolution");
                }
            }
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
            return UcliToolResult.Ok(new JObject { ["path"] = path, ["applied"] = new JArray(applied) }, $"Created PanelSettings at {path}");
        }

        /// <summary>`path`, `settings` map -> `{path, applied}`; fails when nothing was recognised.</summary>
        public static UcliToolResult Update(JObject p)
        {
            if (!TryPath(p, out var path, out var failure)) return failure;
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(path);
            if (settings == null) return UcliToolResult.Fail($"No PanelSettings found at {path}");
            if (!(ParamReader.Structured(p, "settings") is JObject map) || map.Count == 0)
            {
                return UcliToolResult.Fail("'settings' dict is required with at least one property to update.");
            }
            var applied = new List<string>();
            Apply(settings, map, applied);
            if (applied.Count == 0) return UcliToolResult.Fail("No recognised properties were applied. Check the key names.");
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
            return UcliToolResult.Ok(new JObject { ["path"] = path, ["applied"] = new JArray(applied) }, $"Updated PanelSettings at {path}");
        }

        /// <summary>The PanelSettings at <paramref name="assetPath"/>, or the first in the project, or a new default one.</summary>
        public static PanelSettings FirstOrDefault()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:PanelSettings"))
            {
                var found = AssetDatabase.LoadAssetAtPath<PanelSettings>(AssetDatabase.GUIDToAssetPath(guid));
                if (found != null) return found;
            }
            return NewAsset(DefaultAssetPath);
        }

        private static PanelSettings NewAsset(string path)
        {
            var folder = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(folder)) AssetPaths.EnsureFolder(folder);
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            AssetDatabase.CreateAsset(settings, path);
            AssetDatabase.SaveAssetIfDirty(settings);
            return settings;
        }

        private static bool TryPath(JObject p, out string path, out UcliToolResult failure)
        {
            failure = null;
            path = null;
            var raw = ParamReader.TextOf(p, "path");
            if (string.IsNullOrEmpty(raw))
            {
                failure = UcliToolResult.Fail("'path' parameter is required.");
                return false;
            }
            if (!AssetPaths.TryNormalize(raw, out path))
            {
                failure = UcliToolResult.Fail(AssetPaths.Refusal(raw, "Invalid path: contains traversal sequences."));
                return false;
            }
            if (!path.EndsWith(AssetExtension, StringComparison.OrdinalIgnoreCase)) path += AssetExtension;
            return true;
        }

        private static void Apply(PanelSettings settings, JObject map, List<string> applied)
        {
            foreach (var entry in map)
            {
                var value = entry.Value;
                switch (entry.Key.Replace("_", "").ToLowerInvariant())
                {
                    case "scalemode":
                        if (TryEnum<PanelScaleMode>(value, out var scaleMode)) { settings.scaleMode = scaleMode; applied.Add("scaleMode"); }
                        break;
                    case "screenmatchmode":
                        if (TryEnum<PanelScreenMatchMode>(value, out var matchMode)) { settings.screenMatchMode = matchMode; applied.Add("screenMatchMode"); }
                        break;
                    case "match":
                        if (ParamReader.FloatValue(value) is float match) { settings.match = Mathf.Clamp01(match); applied.Add("match"); }
                        break;
                    case "referencedpi":
                        if (ParamReader.FloatValue(value) is float referenceDpi) { settings.referenceDpi = referenceDpi; applied.Add("referenceDpi"); }
                        break;
                    case "fallbackdpi":
                        if (ParamReader.FloatValue(value) is float fallbackDpi) { settings.fallbackDpi = fallbackDpi; applied.Add("fallbackDpi"); }
                        break;
                    case "sortingorder":
                        if (ParamReader.IntValue(value) is int sortingOrder) { settings.sortingOrder = sortingOrder; applied.Add("sortingOrder"); }
                        break;
                    case "targetdisplay":
                        if (ParamReader.IntValue(value) is int display) { settings.targetDisplay = display; applied.Add("targetDisplay"); }
                        break;
                    case "clearcolor":
                        settings.clearColor = ParamReader.BoolValue(value) == true;
                        applied.Add("clearColor");
                        break;
                    case "cleardepthstencil":
                        settings.clearDepthStencil = ParamReader.BoolValue(value) == true;
                        applied.Add("clearDepthStencil");
                        break;
                    case "referenceresolution":
                        if (value is JObject resolution)
                        {
                            settings.referenceResolution = new Vector2Int(IntIn(resolution, "width", settings.referenceResolution.x), IntIn(resolution, "height", settings.referenceResolution.y));
                            applied.Add("referenceResolution");
                        }
                        break;
                    case "colorclearvalue":
                        if (ColorParsing.TryParse(value, out var color, out _)) { settings.colorClearValue = color; applied.Add("colorClearValue"); }
                        break;
                    case "dynamicatlassettings":
                        if (value is JObject atlas) ApplyAtlas(settings, atlas, applied);
                        break;
                    case "themestylesheet":
                        var themePath = value?.ToString();
                        var theme = string.IsNullOrEmpty(themePath) ? null : AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(themePath);
                        if (theme != null) { settings.themeStyleSheet = theme; applied.Add("themeStyleSheet"); }
                        break;
                }
            }
        }

        private static void ApplyAtlas(PanelSettings settings, JObject map, List<string> applied)
        {
            var atlas = settings.dynamicAtlasSettings;
            if (ParamReader.IntValue(map["minAtlasSize"]) is int min) atlas.minAtlasSize = min;
            if (ParamReader.IntValue(map["maxAtlasSize"]) is int max) atlas.maxAtlasSize = max;
            if (ParamReader.IntValue(map["maxSubTextureSize"]) is int sub) atlas.maxSubTextureSize = sub;
            if (TryEnum<DynamicAtlasFilters>(map["activeFilters"], out var filters)) atlas.activeFilters = filters;
            settings.dynamicAtlasSettings = atlas;
            applied.Add("dynamicAtlasSettings");
        }

        private static int IntIn(JObject map, string key, int fallback) => ParamReader.IntValue(map[key]) is int value ? value : fallback;

        private static bool TryEnum<T>(JToken token, out T value) where T : struct
        {
            value = default;
            var text = token?.ToString();
            return !string.IsNullOrEmpty(text) && Enum.TryParse(text, true, out value);
        }
    }
}
