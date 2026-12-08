using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// A `properties` map applied to a material: the structured entries `shader`, `color` (`[r,g,b,a]` or `{name, value}`),
    /// `float` (`{name, value}`) and `texture` (`{name, path}`), then every other key as a shader property name.
    /// </summary>
    internal static class MaterialProperties
    {
        private static readonly string[] StructuredKeys = { "shader", "color", "float", "texture" };

        /// <summary>Applies the map; returns the messages of the entries that could not be applied.</summary>
        public static List<string> Apply(Material material, JObject map)
        {
            var errors = new List<string>();
            var rest = new JObject();
            foreach (var entry in map.Properties())
            {
                if (Array.Exists(StructuredKeys, key => string.Equals(key, entry.Name, StringComparison.OrdinalIgnoreCase))) continue;
                rest[entry.Name] = entry.Value;
            }
            ApplyShader(material, Find(map, "shader"), errors);
            ApplyColor(material, Find(map, "color"), errors);
            ApplyFloat(material, Find(map, "float"), errors);
            ApplyTexture(material, Find(map, "texture"), errors);
            foreach (var entry in rest.Properties())
            {
                var name = MaterialNames.Resolve(material, entry.Name);
                if (!MaterialShaders.TrySetProperty(material, name, entry.Value, out var error)) errors.Add(error ?? $"Could not set '{entry.Name}' on material '{material.name}'.");
            }
            return errors;
        }

        private static JToken Find(JObject map, string key)
        {
            foreach (var entry in map.Properties())
            {
                if (string.Equals(entry.Name, key, StringComparison.OrdinalIgnoreCase)) return entry.Value;
            }
            return null;
        }

        private static void ApplyShader(Material material, JToken token, List<string> errors)
        {
            if (token == null || token.Type != JTokenType.String) return;
            var shader = MaterialShaders.Resolve(token.ToString());
            if (shader == null) errors.Add($"Could not find shader: {token}");
            else if (material.shader != shader) material.shader = shader;
        }

        private static void ApplyColor(Material material, JToken token, List<string> errors)
        {
            if (token == null) return;
            var name = (token as JObject)?["name"]?.ToString() ?? MaterialNames.MainColor(material);
            var value = token is JObject structured ? structured["value"] : token;
            if (value == null) return;
            if (!ColorParsing.TryParse(value, out var color, out var error)) errors.Add($"Invalid color for '{name}': {error}");
            else if (material.HasProperty(name)) material.SetColor(name, color);
            else errors.Add($"Material has no color property '{name}'.");
        }

        private static void ApplyFloat(Material material, JToken token, List<string> errors)
        {
            if (!(token is JObject structured)) return;
            var name = structured["name"]?.ToString();
            var value = structured["value"];
            if (string.IsNullOrEmpty(name) || value == null || (value.Type != JTokenType.Float && value.Type != JTokenType.Integer)) return;
            if (material.HasProperty(name)) material.SetFloat(name, value.Value<float>());
            else errors.Add($"Material has no float property '{name}'.");
        }

        private static void ApplyTexture(Material material, JToken token, List<string> errors)
        {
            if (!(token is JObject structured)) return;
            var path = (structured["path"] ?? structured["Path"])?.ToString();
            if (string.IsNullOrEmpty(path) || !AssetPaths.TryNormalize(path, out var normalised)) return;
            var name = MaterialNames.Resolve(material, (structured["name"] ?? structured["Name"])?.ToString() ?? "_BaseMap");
            var texture = AssetDatabase.LoadAssetAtPath<Texture>(normalised);
            if (texture == null) errors.Add($"No texture at '{normalised}'.");
            else if (material.HasProperty(name)) material.SetTexture(name, texture);
            else errors.Add($"Material has no texture property '{name}'.");
        }
    }
}
