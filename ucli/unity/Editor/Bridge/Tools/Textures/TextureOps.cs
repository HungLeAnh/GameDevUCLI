using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `tex create|create-sprite|modify|delete|apply-pattern|apply-gradient|apply-noise|set-import-settings`. Textures are
    /// image files (PNG, or JPG for `.jpg`) in the project, written and imported; sizes above the recommended maximum give a
    /// warning in the answer, above <see cref="HardLimit"/> an error.
    /// </summary>
    internal static class TextureOps
    {
        public const int RecommendedSide = 1024;
        public const int RecommendedPixels = 1024 * 1024;
        public const int RecommendedNoiseWork = 4000000;
        public const int HardLimit = 8192;
        public const int DefaultSize = 64;
        public const int DefaultPatternSize = 8;
        public const float DefaultNoiseScale = 0.1f;
        public const string LinearGradient = "linear";
        public const string RadialGradient = "radial";

        /// <summary>`path`, `width`, `height`, `fillColor`, `pattern`, `patternSize`, `palette`, `pixels`, `imagePath`, `importSettings`, `spriteSettings` -> `{path, width, height, asSprite, warnings}`.</summary>
        public static UcliToolResult Create(JObject p) => CreateTexture(p, false);

        /// <summary>Like <see cref="Create"/>, set up as a single Sprite.</summary>
        public static UcliToolResult CreateSprite(JObject p) => CreateTexture(p, true);

        /// <summary>Paints a pattern as a new image at the path (the same as `create` with a pattern).</summary>
        public static UcliToolResult ApplyPattern(JObject p) => CreateTexture(p, false);

        /// <summary>`path`, `setPixels` (`{x,y,width,height,color|pixels}`), import settings (`import_settings` or `as_sprite`) -> "Texture modified".</summary>
        public static UcliToolResult Modify(JObject p)
        {
            if (!TryPath(p, "modify", out var path, out var failure)) return failure;
            if (!AssetData.Exists(path)) return UcliToolResult.Fail($"Texture not found at path: {path}");
            var setPixels = ParamReader.Structured(p, "setPixels") as JObject;
            var hasImportSettings = HasImportSettings(p);
            if (hasImportSettings && ParamReader.Structured(p, "importSettings") != null && SpriteSettingsToken(p) != null)
            {
                return UcliToolResult.Fail("Cannot specify both 'import_settings' and 'as_sprite'.");
            }
            try
            {
                if (setPixels != null)
                {
                    var failed = ModifyPixels(path, setPixels);
                    if (failed != null) return failed;
                }
                if (hasImportSettings)
                {
                    var failed = ApplyImport(path, p);
                    if (failed != null) return failed;
                }
                return UcliToolResult.Ok(null, $"Texture modified: {path}");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to modify texture: {ex.Message}");
            }
        }

        /// <summary>`path` -> the texture deleted through the AssetDatabase.</summary>
        public static UcliToolResult Delete(JObject p)
        {
            if (!TryPath(p, "delete", out var path, out var failure)) return failure;
            if (!AssetData.Exists(path)) return UcliToolResult.Fail($"Texture not found at path: {path}");
            return AssetDatabase.DeleteAsset(path)
                ? UcliToolResult.Ok(null, $"Texture deleted: {path}")
                : UcliToolResult.Fail($"Failed to delete texture: {path}");
        }

        /// <summary>`path`, `width`, `height`, `gradientType` (linear, radial), `gradientAngle`, `palette`, `spriteSettings` -> `{path, width, height, gradientType, warnings}`.</summary>
        public static UcliToolResult ApplyGradient(JObject p)
        {
            if (!TryPath(p, "apply_gradient", out var path, out var failure)) return failure;
            var width = ParamReader.IntOf(p, "width") ?? DefaultSize;
            var height = ParamReader.IntOf(p, "height") ?? DefaultSize;
            var warnings = new List<string>();
            if (!ValidateSize(width, height, warnings, out failure)) return failure;
            var type = ParamReader.TextOf(p, "gradientType") ?? LinearGradient;
            var angle = ParamReader.Token(p, "gradientAngle")?.Value<float>() ?? 0f;
            var palette = TexturePixels.ParsePalette(ParamReader.Structured(p, "palette"));
            if (palette == null || palette.Count < 2) palette = TexturePixels.BlackToWhite();

            var pixels = new Color32[width * height];
            if (type == RadialGradient) TexturePixels.RadialGradient(pixels, width, height, palette);
            else TexturePixels.LinearGradient(pixels, width, height, palette, angle);
            failure = Write(path, pixels, width, height, p, "gradient");
            if (failure != null) return failure;
            return UcliToolResult.Ok(Described(path, width, height, warnings, ("gradientType", type)), $"Gradient texture created at '{path}' ({width}x{height})");
        }

        /// <summary>`path`, `width`, `height`, `noiseScale`, `octaves`, `palette`, `spriteSettings` -> `{path, width, height, noiseScale, octaves, warnings}`.</summary>
        public static UcliToolResult ApplyNoise(JObject p)
        {
            if (!TryPath(p, "apply_noise", out var path, out var failure)) return failure;
            var width = ParamReader.IntOf(p, "width") ?? DefaultSize;
            var height = ParamReader.IntOf(p, "height") ?? DefaultSize;
            var warnings = new List<string>();
            if (!ValidateSize(width, height, warnings, out failure)) return failure;
            var scale = ParamReader.Token(p, "noiseScale")?.Value<float>() ?? DefaultNoiseScale;
            var octaves = ParamReader.IntOf(p, "octaves") ?? 1;
            if (octaves <= 0) return UcliToolResult.Fail("octaves must be greater than 0.");
            if ((long)width * height * octaves > RecommendedNoiseWork) warnings.Add($"Noise workload exceeds recommended max {RecommendedNoiseWork} (got {width}x{height}x{octaves}).");
            var palette = TexturePixels.ParsePalette(ParamReader.Structured(p, "palette"));
            if (palette == null || palette.Count < 2) palette = TexturePixels.BlackToWhite();

            var pixels = new Color32[width * height];
            TexturePixels.Noise(pixels, width, height, palette, scale, octaves, UnityEngine.Random.Range(0f, 1000f), UnityEngine.Random.Range(0f, 1000f));
            failure = Write(path, pixels, width, height, p, "noise");
            if (failure != null) return failure;
            return UcliToolResult.Ok(Described(path, width, height, warnings, ("noiseScale", new JValue(scale)), ("octaves", new JValue(octaves))), $"Noise texture created at '{path}' ({width}x{height})");
        }

        /// <summary>`path`, `import_settings` (importer fields) or `as_sprite` (bool or `{pivot, pixelsPerUnit}`) -> `{path}`.</summary>
        public static UcliToolResult SetImportSettings(JObject p)
        {
            if (!TryPath(p, "set_import_settings", out var path, out var failure)) return failure;
            if (!AssetData.Exists(path)) return UcliToolResult.Fail($"Texture not found at path: {path}");
            try
            {
                if (!HasImportSettings(p)) return UcliToolResult.Fail("Either 'import_settings' or 'as_sprite' is required.");
                var failed = ApplyImport(path, p);
                if (failed != null) return failed;
                return UcliToolResult.Ok(new JObject { ["path"] = path }, $"Import settings updated for: {path}");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to set import settings: {ex.Message}");
            }
        }

        private static UcliToolResult CreateTexture(JObject p, bool asSprite)
        {
            if (!TryPath(p, "create", out var path, out var failure)) return failure;
            var imagePath = ParamReader.TextOf(p, "imagePath");
            var hasImage = !string.IsNullOrEmpty(imagePath);
            var width = ParamReader.IntOf(p, "width") ?? DefaultSize;
            var height = ParamReader.IntOf(p, "height") ?? DefaultSize;
            var warnings = new List<string>();
            if (!hasImage && !ValidateSize(width, height, warnings, out failure)) return failure;

            var fill = ParamReader.Structured(ParamReader.Token(p, "fillColor"));
            var pattern = ParamReader.TextOf(p, "pattern");
            var pixelData = ParamReader.Structured(p, "pixels");
            if (hasImage && (fill != null || pattern != null || pixelData != null)) return UcliToolResult.Fail("imagePath cannot be combined with fillColor, pattern, or pixels.");
            var patternSize = ParamReader.IntOf(p, "patternSize") ?? DefaultPatternSize;
            if (!hasImage && pattern != null && patternSize <= 0) return UcliToolResult.Fail("patternSize must be greater than 0.");

            try
            {
                Color32[] pixels;
                if (hasImage)
                {
                    if (!TextureFiles.TryLoad(imagePath, out pixels, out width, out height)) return UcliToolResult.Fail($"Image file not found at '{imagePath}'.");
                    if (!ValidateSize(width, height, warnings, out failure)) return failure;
                }
                else
                {
                    pixels = new Color32[width * height];
                    if (fill != null) TexturePixels.Fill(pixels, TexturePixels.ParseColor32(fill));
                    if (pattern != null) TexturePixels.Pattern(pixels, width, height, pattern, TexturePixels.ParsePalette(ParamReader.Structured(p, "palette")), patternSize);
                    if (pixelData != null) TexturePixels.ApplyData(pixels, width, height, pixelData, 0, 0, width, height);
                }

                var saved = TextureFiles.Save(path, pixels, width, height);
                if (saved != null) return UcliToolResult.Fail(saved);
                var importSettings = ParamReader.Structured(p, "importSettings");
                var spriteSettings = ParamReader.Token(p, "spriteSettings");
                if (importSettings is JObject settings) TextureImportSettings.Apply(path, settings);
                else if (asSprite || spriteSettings != null) TextureImportSettings.ApplyAsSprite(path, spriteSettings);

                var sprite = asSprite || spriteSettings != null || (importSettings as JObject)?["textureType"]?.ToString() == "Sprite";
                return UcliToolResult.Ok(Described(path, width, height, warnings, ("asSprite", new JValue(sprite))),
                    $"Texture created at '{path}' ({width}x{height})" + (asSprite ? " as sprite" : ""));
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to create texture: {ex.Message}");
            }
        }

        private static UcliToolResult ModifyPixels(string path, JObject setPixels)
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null) return UcliToolResult.Fail($"Failed to load texture at path: {path}");
            if (!TextureFiles.TryLoad(path, out var pixels, out var width, out var height)) return UcliToolResult.Fail($"Failed to load texture at path: {path}");
            var x = setPixels["x"]?.Value<int>() ?? 0;
            var y = setPixels["y"]?.Value<int>() ?? 0;
            var regionWidth = setPixels["width"]?.Value<int>() ?? 1;
            var regionHeight = setPixels["height"]?.Value<int>() ?? 1;
            if (regionWidth <= 0 || regionHeight <= 0) return UcliToolResult.Fail("setPixels width and height must be positive.");

            if (setPixels["pixels"] != null) TexturePixels.ApplyData(pixels, width, height, setPixels["pixels"], x, y, regionWidth, regionHeight);
            else if (setPixels["color"] != null) TexturePixels.FillRegion(pixels, width, height, x, y, regionWidth, regionHeight, TexturePixels.ParseColor32(ParamReader.Structured(setPixels["color"])));
            else return UcliToolResult.Fail("setPixels requires 'color' or 'pixels'.");

            var saved = TextureFiles.Save(path, pixels, width, height);
            return saved == null ? null : UcliToolResult.Fail(saved);
        }

        private static UcliToolResult ApplyImport(string path, JObject p)
        {
            var settings = ParamReader.Structured(p, "importSettings");
            var sprite = SpriteSettingsToken(p);
            if (settings != null && sprite != null) return UcliToolResult.Fail("Cannot specify both 'import_settings' and 'as_sprite'. Use 'import_settings' with textureType='Sprite' instead.");
            if (settings is JObject map) TextureImportSettings.Apply(path, map);
            else if (sprite != null && (sprite.Type != JTokenType.Boolean || sprite.Value<bool>())) TextureImportSettings.ApplyAsSprite(path, sprite.Type == JTokenType.Object ? sprite : null);
            return null;
        }

        private static bool HasImportSettings(JObject p)
        {
            var settings = ParamReader.Structured(p, "importSettings") as JObject;
            var sprite = SpriteSettingsToken(p);
            return (settings != null && settings.HasValues)
                   || (sprite is JObject spriteMap && spriteMap.HasValues)
                   || (sprite != null && sprite.Type == JTokenType.Boolean && sprite.Value<bool>());
        }

        private static JToken SpriteSettingsToken(JObject p) => ParamReader.Structured(p, "as_sprite") ?? ParamReader.Token(p, "spriteSettings");

        private static UcliToolResult Write(string path, Color32[] pixels, int width, int height, JObject p, string kind)
        {
            var saved = TextureFiles.Save(path, pixels, width, height);
            if (saved != null) return UcliToolResult.Fail($"Failed to create {kind} texture: {saved}");
            var spriteSettings = ParamReader.Token(p, "spriteSettings");
            if (spriteSettings != null) TextureImportSettings.ApplyAsSprite(path, spriteSettings);
            return null;
        }

        private static JObject Described(string path, int width, int height, List<string> warnings, params (string, JToken)[] extras)
        {
            var data = new JObject { ["path"] = path, ["width"] = width, ["height"] = height };
            foreach (var (key, value) in extras) data[key] = value;
            data["warnings"] = warnings.Count > 0 ? new JArray(warnings) : (JToken)JValue.CreateNull();
            return data;
        }

        private static bool ValidateSize(int width, int height, List<string> warnings, out UcliToolResult failure)
        {
            failure = null;
            if (width <= 0 || height <= 0) failure = UcliToolResult.Fail($"Invalid dimensions: {width}x{height}. Must be positive.");
            else if (width > HardLimit || height > HardLimit) failure = UcliToolResult.Fail($"Dimensions {width}x{height} exceed the limit of {HardLimit} per side.");
            if (failure != null) return false;
            if (width > RecommendedSide || height > RecommendedSide) warnings.Add($"Dimensions exceed recommended max {RecommendedSide} per side (got {width}x{height}).");
            if ((long)width * height > RecommendedPixels) warnings.Add($"Total pixels exceed recommended max {RecommendedPixels} (got {width}x{height}).");
            return true;
        }

        private static bool TryPath(JObject p, string action, out string path, out UcliToolResult failure)
        {
            path = null;
            failure = null;
            var raw = ParamReader.TextOf(p, "path");
            if (string.IsNullOrEmpty(raw))
            {
                failure = UcliToolResult.Fail($"'path' is required for {action}.");
                return false;
            }
            if (AssetPaths.TryNormalize(raw, out path)) return true;
            failure = UcliToolResult.Fail(AssetPaths.Refusal(raw, $"Invalid path '{raw}': contains traversal sequences."));
            return false;
        }
    }
}
