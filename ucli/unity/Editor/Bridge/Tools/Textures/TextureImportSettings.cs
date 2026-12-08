using System;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// A texture's `TextureImporter` set from a JSON map: `textureType`, `textureShape`, `sRGBTexture`, `alphaSource`,
    /// `alphaIsTransparency`, `isReadable`, `mipmapEnabled`, `mipmapFilter`, `wrapMode`, `wrapModeU`, `wrapModeV`,
    /// `filterMode`, `anisoLevel`, `maxTextureSize`, `textureCompression`, `crunchedCompression`, `compressionQuality` and
    /// the sprite keys `spriteImportMode`, `spritePixelsPerUnit`, `spritePivot`, `spriteMeshType`, `spriteExtrude`.
    /// A key that is absent is left alone; an enum value that names nothing is skipped.
    /// </summary>
    internal static class TextureImportSettings
    {
        /// <summary>Applies the map to the texture at <paramref name="path"/> and reimports it; false when the asset has no texture importer.</summary>
        public static bool Apply(string path, JObject settings)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return false;
            SetEnum<TextureImporterType>(settings, "textureType", value => importer.textureType = value);
            SetEnum<TextureImporterShape>(settings, "textureShape", value => importer.textureShape = value);
            SetBool(settings, "sRGBTexture", value => importer.sRGBTexture = value);
            SetEnum<TextureImporterAlphaSource>(settings, "alphaSource", value => importer.alphaSource = value);
            SetBool(settings, "alphaIsTransparency", value => importer.alphaIsTransparency = value);
            SetBool(settings, "isReadable", value => importer.isReadable = value);
            SetBool(settings, "mipmapEnabled", value => importer.mipmapEnabled = value);
            SetEnum<TextureImporterMipFilter>(settings, "mipmapFilter", value => importer.mipmapFilter = value);
            SetEnum<TextureWrapMode>(settings, "wrapMode", value => importer.wrapMode = value);
            SetEnum<TextureWrapMode>(settings, "wrapModeU", value => importer.wrapModeU = value);
            SetEnum<TextureWrapMode>(settings, "wrapModeV", value => importer.wrapModeV = value);
            SetEnum<FilterMode>(settings, "filterMode", value => importer.filterMode = value);
            SetInt(settings, "anisoLevel", value => importer.anisoLevel = value);
            SetInt(settings, "maxTextureSize", value => importer.maxTextureSize = value);
            SetEnum<TextureImporterCompression>(settings, "textureCompression", value => importer.textureCompression = value);
            SetBool(settings, "crunchedCompression", value => importer.crunchedCompression = value);
            SetInt(settings, "compressionQuality", value => importer.compressionQuality = value);
            SetEnum<SpriteImportMode>(settings, "spriteImportMode", value => importer.spriteImportMode = value);
            if (settings["spritePixelsPerUnit"] != null) importer.spritePixelsPerUnit = settings["spritePixelsPerUnit"].Value<float>();
            if (TryPivot(settings["spritePivot"], out var pivot)) importer.spritePivot = pivot;
            ApplyMeshSettings(importer, settings);
            importer.SaveAndReimport();
            return true;
        }

        /// <summary>Makes the texture a single Sprite; `spriteSettings` may give `pivot` `[x,y]` and `pixelsPerUnit`.</summary>
        public static bool ApplyAsSprite(string path, JToken spriteSettings)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return false;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            if (spriteSettings is JObject settings)
            {
                if (TryPivot(settings["pivot"], out var pivot)) importer.spritePivot = pivot;
                if (settings["pixelsPerUnit"] != null) importer.spritePixelsPerUnit = settings["pixelsPerUnit"].Value<float>();
            }
            importer.SaveAndReimport();
            return true;
        }

        private static void ApplyMeshSettings(TextureImporter importer, JObject settings)
        {
            var current = new TextureImporterSettings();
            importer.ReadTextureSettings(current);
            var changed = false;
            SetEnum<SpriteMeshType>(settings, "spriteMeshType", value =>
            {
                current.spriteMeshType = value;
                changed = true;
            });
            if (settings["spriteExtrude"] != null)
            {
                current.spriteExtrude = (uint)settings["spriteExtrude"].Value<int>();
                changed = true;
            }
            if (changed) importer.SetTextureSettings(current);
        }

        private static bool TryPivot(JToken token, out Vector2 pivot)
        {
            pivot = default;
            if (!(token is JArray array) || array.Count < 2) return false;
            pivot = new Vector2(array[0].Value<float>(), array[1].Value<float>());
            return true;
        }

        private static void SetBool(JObject settings, string key, Action<bool> set)
        {
            if (settings[key] != null) set(settings[key].Value<bool>());
        }

        private static void SetInt(JObject settings, string key, Action<int> set)
        {
            if (settings[key] != null) set(settings[key].Value<int>());
        }

        private static void SetEnum<T>(JObject settings, string key, Action<T> set) where T : struct
        {
            var token = settings[key];
            if (token == null) return;
            var text = token.ToString();
            if (Enum.TryParse(text, true, out T value) || Enum.TryParse(text.Replace("_", "").Replace("-", ""), true, out value)) set(value);
        }
    }
}
