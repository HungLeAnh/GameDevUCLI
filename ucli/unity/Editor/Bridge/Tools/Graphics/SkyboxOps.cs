using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `gfx skybox-*`: the active scene's environment (RenderSettings): skybox material, ambient light, fog, reflections and
    /// the sun. Every change marks the scene dirty; nothing is saved except the skybox material `skybox-set-properties` edits.
    /// </summary>
    internal static class SkyboxOps
    {
        private static Texture CustomReflection
        {
#if UNITY_2022_1_OR_NEWER
            get => RenderSettings.customReflectionTexture;
            set => RenderSettings.customReflectionTexture = value;
#else
            get => RenderSettings.customReflection;
            set => RenderSettings.customReflection = value as Cubemap;
#endif
        }

        /// <summary>The whole environment: `{skybox, ambient, fog, reflection, sun, subtractiveShadowColor}`.</summary>
        public static UcliToolResult Get(JObject p)
        {
            var sun = RenderSettings.sun;
            var ambient = Ambient();
            ambient.Property("intensity").AddBeforeSelf(new JProperty("ambientLight", GraphicsJson.Of(RenderSettings.ambientLight)));
            var data = new JObject
            {
                ["skybox"] = Skybox(RenderSettings.skybox),
                ["ambient"] = ambient,
                ["fog"] = Fog(),
                ["reflection"] = Reflection(),
                ["sun"] = sun != null ? new JObject { ["name"] = sun.gameObject.name, ["instanceID"] = ObjectIds.Of(sun.gameObject) } : (JToken)JValue.CreateNull(),
                ["subtractiveShadowColor"] = GraphicsJson.Of(RenderSettings.subtractiveShadowColor),
            };
            return UcliToolResult.Ok(data, "Environment settings retrieved.");
        }

        /// <summary>`material_path` (or `material` / `path`): a material asset that becomes the skybox.</summary>
        public static UcliToolResult SetMaterial(JObject p)
        {
            var path = ParamReader.TextOf(p, "material_path") ?? ParamReader.TextOf(p, "material") ?? ParamReader.TextOf(p, "path");
            if (string.IsNullOrEmpty(path)) return UcliToolResult.Fail("'material' (asset path) is required.");
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null) return UcliToolResult.Fail($"Material not found at '{path}'.");
            RenderSettings.skybox = material;
            SceneChanges.MarkActiveSceneDirty();
            var data = new JObject { ["material"] = material.name, ["shader"] = material.shader.name, ["path"] = path };
            return UcliToolResult.Ok(data, $"Skybox set to '{material.name}' (shader: {material.shader.name}).");
        }

        /// <summary>`properties` (or `parameters`) = `{name: value}` on the skybox material; a name may leave out its leading `_`.</summary>
        public static UcliToolResult SetProperties(JObject p)
        {
            var material = RenderSettings.skybox;
            if (material == null) return UcliToolResult.Fail("No skybox material is set.");
            if (!((ParamReader.Structured(p, "properties") ?? ParamReader.Structured(p, "parameters")) is JObject properties))
            {
                return UcliToolResult.Fail("'properties' dict is required.");
            }
            Undo.RecordObject(material, "Set Skybox Properties");
            var set = new List<string>();
            var failed = new List<string>();
            foreach (var entry in properties.Properties())
            {
                var name = material.HasProperty(entry.Name) ? entry.Name : material.HasProperty("_" + entry.Name) ? "_" + entry.Name : null;
                (name != null && TrySetProperty(material, name, entry.Value) ? set : failed).Add(entry.Name);
            }
            EditorUtility.SetDirty(material);
            if (AssetDatabase.GetAssetPath(material).StartsWith("Assets/", StringComparison.Ordinal)) AssetDatabase.SaveAssetIfDirty(material);
            SceneChanges.MarkActiveSceneDirty();
            var data = new JObject { ["material"] = material.name, ["set"] = GraphicsJson.Strings(set), ["failed"] = GraphicsJson.Strings(failed) };
            return UcliToolResult.Ok(data, $"Set {set.Count} property(ies) on skybox material '{material.name}'.");
        }

        /// <summary>`ambient_mode` (or `mode`), `color` (or `sky_color`), `equator_color`, `ground_color`, `intensity`.</summary>
        public static UcliToolResult SetAmbient(JObject p)
        {
            var modeToken = ParamReader.Token(p, "ambient_mode") ?? ParamReader.Token(p, "mode");
            AmbientMode mode = default(AmbientMode);
            if (modeToken != null && !GraphicsJson.TryEnum(modeToken, out mode))
            {
                return UcliToolResult.Fail($"Invalid ambient mode '{modeToken}'. Valid: Skybox, Trilight, Flat, Custom.");
            }
            if (modeToken != null) RenderSettings.ambientMode = mode;
            var sky = GraphicsJson.ColorOf(ParamReader.Token(p, "color") ?? ParamReader.Token(p, "sky_color"));
            if (sky.HasValue) RenderSettings.ambientSkyColor = sky.Value;
            var equator = GraphicsJson.ColorOf(ParamReader.Token(p, "equator_color"));
            if (equator.HasValue) RenderSettings.ambientEquatorColor = equator.Value;
            var ground = GraphicsJson.ColorOf(ParamReader.Token(p, "ground_color"));
            if (ground.HasValue) RenderSettings.ambientGroundColor = ground.Value;
            var intensity = GraphicsJson.FloatOf(p, "intensity");
            if (intensity.HasValue) RenderSettings.ambientIntensity = intensity.Value;
            SceneChanges.MarkActiveSceneDirty();
            return UcliToolResult.Ok(Ambient(), $"Ambient lighting updated (mode: {RenderSettings.ambientMode}).");
        }

        /// <summary>`fog_enabled`, `fog_mode`, `fog_color`, `fog_density`, `fog_start`, `fog_end` (each also without its `fog_` prefix).</summary>
        public static UcliToolResult SetFog(JObject p)
        {
            var modeToken = Either(p, "fog_mode", "mode");
            FogMode mode = default(FogMode);
            if (modeToken != null && !GraphicsJson.TryEnum(modeToken, out mode))
            {
                return UcliToolResult.Fail($"Invalid fog mode '{modeToken}'. Valid: Linear, Exponential, ExponentialSquared.");
            }
            var enabled = GraphicsJson.BoolOf(Either(p, "fog_enabled", "enabled"));
            if (enabled.HasValue) RenderSettings.fog = enabled.Value;
            if (modeToken != null) RenderSettings.fogMode = mode;
            var color = GraphicsJson.ColorOf(Either(p, "fog_color", "color"));
            if (color.HasValue) RenderSettings.fogColor = color.Value;
            var density = GraphicsJson.FloatOf(Either(p, "fog_density", "density"));
            if (density.HasValue) RenderSettings.fogDensity = density.Value;
            var start = GraphicsJson.FloatOf(Either(p, "fog_start", "start"));
            if (start.HasValue) RenderSettings.fogStartDistance = start.Value;
            var end = GraphicsJson.FloatOf(Either(p, "fog_end", "end"));
            if (end.HasValue) RenderSettings.fogEndDistance = end.Value;
            SceneChanges.MarkActiveSceneDirty();
            return UcliToolResult.Ok(Fog(), $"Fog settings updated (enabled: {RenderSettings.fog}, mode: {RenderSettings.fogMode}).");
        }

        /// <summary>`intensity`, `bounces`, `reflection_mode` (or `mode`), `resolution`, `cubemap_path` (or `path`).</summary>
        public static UcliToolResult SetReflection(JObject p)
        {
            var modeToken = Either(p, "reflection_mode", "mode");
            DefaultReflectionMode mode = default(DefaultReflectionMode);
            if (modeToken != null && !GraphicsJson.TryEnum(modeToken, out mode))
            {
                return UcliToolResult.Fail($"Invalid reflection mode '{modeToken}'. Valid: Skybox, Custom.");
            }
            var cubemapPath = ParamReader.TextOf(p, "cubemap_path") ?? ParamReader.TextOf(p, "path");
            Texture cubemap = null;
            if (!string.IsNullOrEmpty(cubemapPath))
            {
                cubemap = AssetDatabase.LoadAssetAtPath<Texture>(cubemapPath);
                if (cubemap == null) return UcliToolResult.Fail($"Cubemap not found at '{cubemapPath}'.");
            }
            var intensity = GraphicsJson.FloatOf(p, "intensity");
            if (intensity.HasValue) RenderSettings.reflectionIntensity = intensity.Value;
            var bounces = ParamReader.IntOf(p, "bounces");
            if (bounces.HasValue) RenderSettings.reflectionBounces = bounces.Value;
            if (modeToken != null) RenderSettings.defaultReflectionMode = mode;
            var resolution = ParamReader.IntOf(p, "resolution");
            if (resolution.HasValue) RenderSettings.defaultReflectionResolution = resolution.Value;
            if (cubemap != null) CustomReflection = cubemap;
            SceneChanges.MarkActiveSceneDirty();
            return UcliToolResult.Ok(Reflection(),
                $"Reflection settings updated (intensity: {RenderSettings.reflectionIntensity}, bounces: {RenderSettings.reflectionBounces}).");
        }

        /// <summary>`target` (or `name`): a GameObject with a Light, which becomes the sun.</summary>
        public static UcliToolResult SetSun(JObject p)
        {
            var target = ParamReader.TextOf(p, "target") ?? ParamReader.TextOf(p, "name");
            if (string.IsNullOrEmpty(target)) return UcliToolResult.Fail("'target' (light GameObject name or instance ID) is required.");
            var go = TargetResolver.FindTarget(target, null);
            if (go == null) return UcliToolResult.Fail($"GameObject '{target}' not found.");
            var light = go.GetComponent<Light>();
            if (light == null) return UcliToolResult.Fail($"'{go.name}' does not have a Light component.");
            RenderSettings.sun = light;
            SceneChanges.MarkActiveSceneDirty();
            var data = new JObject { ["name"] = go.name, ["instanceID"] = ObjectIds.Of(go), ["lightType"] = light.type.ToString() };
            return UcliToolResult.Ok(data, $"Sun source set to '{go.name}'.");
        }

        private static JToken Skybox(Material material)
        {
            if (material == null) return JValue.CreateNull();
            var properties = new JArray();
            var shader = material.shader;
            for (var i = 0; i < shader.GetPropertyCount(); i++)
            {
                var name = shader.GetPropertyName(i);
                var type = shader.GetPropertyType(i);
                properties.Add(new JObject { ["name"] = name, ["type"] = type.ToString(), ["value"] = PropertyValue(material, name, type) });
            }
            return new JObject
            {
                ["name"] = material.name,
                ["shader"] = shader.name,
                ["path"] = AssetDatabase.GetAssetPath(material),
                ["properties"] = properties,
            };
        }

        private static JToken PropertyValue(Material material, string name, ShaderPropertyType type)
        {
            switch (type)
            {
                case ShaderPropertyType.Color:
                    return GraphicsJson.Of(material.GetColor(name));
                case ShaderPropertyType.Float:
                case ShaderPropertyType.Range:
                    return new JValue(material.GetFloat(name));
                case ShaderPropertyType.Vector:
                    var vector = material.GetVector(name);
                    return GraphicsJson.Floats(vector.x, vector.y, vector.z, vector.w);
                case ShaderPropertyType.Texture:
                    var texture = material.GetTexture(name);
                    return texture != null ? AssetDatabase.GetAssetPath(texture) : null;
                case ShaderPropertyType.Int:
                    return material.GetInteger(name);
                default:
                    return JValue.CreateNull();
            }
        }

        private static bool TrySetProperty(Material material, string name, JToken value)
        {
            var index = material.shader.FindPropertyIndex(name);
            if (index < 0) return false;
            try
            {
                switch (material.shader.GetPropertyType(index))
                {
                    case ShaderPropertyType.Color:
                        var color = GraphicsJson.ColorOf(value);
                        if (color == null) return false;
                        material.SetColor(name, color.Value);
                        return true;
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range:
                        var number = GraphicsJson.FloatOf(value);
                        if (number == null) return false;
                        material.SetFloat(name, number.Value);
                        return true;
                    case ShaderPropertyType.Vector:
                        if (!(ParamReader.Structured(value) is JArray parts) || parts.Count < 2) return false;
                        material.SetVector(name, new Vector4(GraphicsJson.FloatOf(parts[0]) ?? 0f, GraphicsJson.FloatOf(parts[1]) ?? 0f,
                            parts.Count > 2 ? GraphicsJson.FloatOf(parts[2]) ?? 0f : 0f, parts.Count > 3 ? GraphicsJson.FloatOf(parts[3]) ?? 0f : 0f));
                        return true;
                    case ShaderPropertyType.Texture:
                        if (value == null || value.Type == JTokenType.Null)
                        {
                            material.SetTexture(name, null);
                            return true;
                        }
                        var texture = AssetDatabase.LoadAssetAtPath<Texture>(value.ToString());
                        if (texture == null) return false;
                        material.SetTexture(name, texture);
                        return true;
                    case ShaderPropertyType.Int:
                        var whole = GraphicsJson.IntOf(value);
                        if (whole == null) return false;
                        material.SetInteger(name, whole.Value);
                        return true;
                    default:
                        return false;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static JObject Ambient() => new JObject
        {
            ["mode"] = RenderSettings.ambientMode.ToString(),
            ["skyColor"] = GraphicsJson.Of(RenderSettings.ambientSkyColor),
            ["equatorColor"] = GraphicsJson.Of(RenderSettings.ambientEquatorColor),
            ["groundColor"] = GraphicsJson.Of(RenderSettings.ambientGroundColor),
            ["intensity"] = new JValue(RenderSettings.ambientIntensity),
        };

        private static JObject Fog() => new JObject
        {
            ["enabled"] = RenderSettings.fog,
            ["mode"] = RenderSettings.fogMode.ToString(),
            ["color"] = GraphicsJson.Of(RenderSettings.fogColor),
            ["density"] = new JValue(RenderSettings.fogDensity),
            ["startDistance"] = new JValue(RenderSettings.fogStartDistance),
            ["endDistance"] = new JValue(RenderSettings.fogEndDistance),
        };

        private static JObject Reflection()
        {
            var cubemap = CustomReflection;
            return new JObject
            {
                ["intensity"] = new JValue(RenderSettings.reflectionIntensity),
                ["bounces"] = RenderSettings.reflectionBounces,
                ["mode"] = RenderSettings.defaultReflectionMode.ToString(),
                ["resolution"] = RenderSettings.defaultReflectionResolution,
                ["customCubemap"] = cubemap != null ? AssetDatabase.GetAssetPath(cubemap) : null,
            };
        }

        private static JToken Either(JObject p, string key, string alias) => ParamReader.Token(p, key) ?? ParamReader.Token(p, alias);
    }
}
