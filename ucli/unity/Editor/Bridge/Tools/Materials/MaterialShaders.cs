using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The shader a new material gets, and a material's shader properties set from JSON.</summary>
    internal static class MaterialShaders
    {
        /// <summary>
        /// The shader named <paramref name="requested"/> (its name, or the path of a shader asset), or when none is asked
        /// for the project's default: the render pipeline's default material's shader, else Standard.
        /// </summary>
        public static Shader Resolve(string requested)
        {
            if (!string.IsNullOrWhiteSpace(requested))
            {
                var name = requested.Trim();
                return Shader.Find(name) ?? AssetDatabase.LoadAssetAtPath<Shader>(name);
            }
            var pipeline = GraphicsSettings.currentRenderPipeline;
            var fromPipeline = pipeline != null && pipeline.defaultMaterial != null ? pipeline.defaultMaterial.shader : null;
            return fromPipeline != null ? fromPipeline : Shader.Find("Standard");
        }

        /// <summary>
        /// Sets each entry of <paramref name="map"/> on the material: a shader property by name (with or without its leading
        /// underscore; `color` is the main color), else a member of the Material itself (`renderQueue`).
        /// Returns one message per entry that could not be applied; <paramref name="applied"/> counts those that were.
        /// </summary>
        public static List<string> Apply(Material material, JObject map, out int applied)
        {
            var errors = new List<string>();
            applied = 0;
            foreach (var entry in map.Properties())
            {
                if (entry.Name == "shader") continue; // chosen when the material is made
                if (TrySetProperty(material, entry.Name, entry.Value, out var error))
                {
                    applied++;
                    continue;
                }
                if (error == null && PropertyWriter.TrySet(material, entry.Name, entry.Value, out error))
                {
                    applied++;
                    continue;
                }
                errors.Add(error ?? $"Could not set '{entry.Name}' on material '{material.name}'.");
            }
            return errors;
        }

        /// <summary>False with no error when the material has no such shader property; false with an error when the value does not fit it.</summary>
        internal static bool TrySetProperty(Material material, string name, JToken value, out string error)
        {
            error = null;
            var property = FindProperty(material, name);
            if (property == null) return false;
            try
            {
                switch (material.shader.GetPropertyType(material.shader.FindPropertyIndex(property)))
                {
                    case ShaderPropertyType.Color:
                        if (!ColorParsing.TryParse(value, out var color, out var colorError))
                        {
                            error = $"Could not set shader property '{property}': {colorError}";
                            return false;
                        }
                        material.SetColor(property, color);
                        return true;
                    case ShaderPropertyType.Vector:
                        material.SetVector(property, value.ToObject<Vector4>(UnityJson.Serializer));
                        return true;
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range:
                        material.SetFloat(property, value.Value<float>());
                        return true;
                    case ShaderPropertyType.Texture:
                        return TrySetTexture(material, property, value, out error);
                    default:
                        return false;
                }
            }
            catch (System.Exception ex)
            {
                error = $"Could not set shader property '{property}': {ex.Message}";
                return false;
            }
        }

        private static bool TrySetTexture(Material material, string property, JToken value, out string error)
        {
            error = null;
            if (value.Type == JTokenType.Null)
            {
                material.SetTexture(property, null);
                return true;
            }
            if (!AssetPaths.TryNormalize(value.ToString(), out var path) || AssetDatabase.LoadAssetAtPath<Texture>(path) == null)
            {
                error = $"No texture at '{value}' for shader property '{property}'.";
                return false;
            }
            material.SetTexture(property, AssetDatabase.LoadAssetAtPath<Texture>(path));
            return true;
        }

        private static string FindProperty(Material material, string name)
        {
            if (material.HasProperty(name)) return name;
            if (name == "color" || name == "Color")
            {
                if (material.HasProperty("_BaseColor")) return "_BaseColor";
                if (material.HasProperty("_Color")) return "_Color";
            }
            var underscored = "_" + (name.Length > 0 ? char.ToUpperInvariant(name[0]) + name.Substring(1) : name);
            return material.HasProperty(underscored) ? underscored : null;
        }
    }
}
