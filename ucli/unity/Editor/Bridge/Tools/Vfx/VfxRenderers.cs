using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// What particle systems, line renderers and trail renderers share: a default material that suits the render
    /// pipeline, the renderer settings every `set-*` command takes, and the info fields every `get-info` prints.
    /// </summary>
    internal static class VfxRenderers
    {
        private static readonly Dictionary<string, Material> DefaultMaterials = new Dictionary<string, Material>();

        private static readonly string[] BuiltInOnlyPrefixes = { "Legacy Shaders/", "Particles/", "Mobile/", "Standard", "Nature/" };

        private static readonly string[] UrpParticleShaders = { "Universal Render Pipeline/Particles/Unlit", "Universal Render Pipeline/Unlit" };
        private static readonly string[] UrpLineShaders = { "Universal Render Pipeline/Unlit", "Universal Render Pipeline/Particles/Unlit" };
        private static readonly string[] HdrpShaders = { "HDRP/Unlit" };
        private static readonly string[] BuiltInFallbackShaders = { "Particles/Standard Unlit", "Sprites/Default", "Unlit/Color" };

        /// <summary>
        /// Gives the renderer a material that works in the active render pipeline when it has none, or one whose shader is
        /// missing, unsupported or made for another pipeline. True when it replaced the material.
        /// </summary>
        public static bool EnsureMaterial(Renderer renderer)
        {
            if (renderer == null) return false;
            var existing = renderer.sharedMaterial;
            if (existing != null && IsUsable(existing) && !IsForAnotherPipeline(existing)) return false;
            var replacement = DefaultMaterial(renderer);
            if (replacement == null) return false;
            Undo.RecordObject(renderer, "Assign default renderer material");
            renderer.sharedMaterial = replacement;
            EditorUtility.SetDirty(renderer);
            return true;
        }

        /// <summary>The material a renderer gets when none is named: the built-in particle or line material, else an unlit one for the active pipeline.</summary>
        public static Material DefaultMaterial(Renderer renderer)
        {
            var particles = renderer is ParticleSystemRenderer;
            var pipeline = PipelineName();
            var key = pipeline + "|" + (particles ? "particles" : "lines");
            if (DefaultMaterials.TryGetValue(key, out var cached) && cached != null) return cached;

            Material material = null;
            if (pipeline == "BuiltIn") material = AssetDatabase.GetBuiltinExtraResource<Material>(particles ? "Default-Particle.mat" : "Default-Line.mat");
            if (material == null)
            {
                var shader = FindShader(ShaderNamesFor(pipeline, particles));
                if (shader == null) return null;
                material = new Material(shader) { name = $"Auto_Default_{(particles ? "ParticleSystem" : "Line")}_{pipeline}", hideFlags = HideFlags.DontSave };
                if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
                if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
                if (particles) material.renderQueue = 3000;
            }
            DefaultMaterials[key] = material;
            return material;
        }

        /// <summary>The material for a command's `materialPath` (an asset path, else the first material of that name); null when none matches.</summary>
        public static Material FindMaterial(string pathOrName) => VfxAssets.Find<Material>(pathOrName);

        /// <summary>`materialPath` names the material; without it the renderer gets the default one. Answers "Set material to X".</summary>
        public static UcliToolResult SetMaterial(Renderer renderer, JObject p, string undoName)
        {
            if (renderer == null) return UcliToolResult.Fail("Renderer not found");
            var path = MaterialPathOf(p);
            if (string.IsNullOrEmpty(path))
            {
                var fallback = DefaultMaterial(renderer);
                if (fallback == null) return UcliToolResult.Fail("materialPath required");
                Undo.RecordObject(renderer, undoName);
                renderer.sharedMaterial = fallback;
                EditorUtility.SetDirty(renderer);
                return UcliToolResult.Ok(null, $"Auto-assigned default material: {fallback.name}");
            }
            var material = FindMaterial(path);
            if (material == null) return UcliToolResult.Fail($"Material not found: {path}");
            Undo.RecordObject(renderer, undoName);
            renderer.sharedMaterial = material;
            EditorUtility.SetDirty(renderer);
            return UcliToolResult.Ok(null, $"Set material to {material.name}");
        }

        /// <summary>The `materialPath` param, or `material` (its short spelling).</summary>
        public static string MaterialPathOf(JObject p) => ParamReader.TextOf(p, "materialPath") ?? ParamReader.TextOf(p, "material");

        /// <summary>shadowCastingMode, receiveShadows, lightProbeUsage, reflectionProbeUsage, motionVectorGenerationMode, sortingOrder, sortingLayerName, sortingLayerID, renderingLayerMask.</summary>
        public static void ApplyCommon(Renderer renderer, JObject p, List<string> changes)
        {
            if (TryEnum<ShadowCastingMode>(p, "shadowCastingMode", out var shadows)) { renderer.shadowCastingMode = shadows; changes.Add("shadowCastingMode"); }
            var receive = VfxTargets.Get(p, "receiveShadows");
            if (receive != null) { renderer.receiveShadows = VfxValues.Bool(receive); changes.Add("receiveShadows"); }
            if (TryEnum<LightProbeUsage>(p, "lightProbeUsage", out var probes)) { renderer.lightProbeUsage = probes; changes.Add("lightProbeUsage"); }
            if (TryEnum<ReflectionProbeUsage>(p, "reflectionProbeUsage", out var reflection)) { renderer.reflectionProbeUsage = reflection; changes.Add("reflectionProbeUsage"); }
            if (TryEnum<MotionVectorGenerationMode>(p, "motionVectorGenerationMode", out var motion)) { renderer.motionVectorGenerationMode = motion; changes.Add("motionVectorGenerationMode"); }
            var order = VfxTargets.Get(p, "sortingOrder");
            if (order != null) { renderer.sortingOrder = VfxValues.Int(order); changes.Add("sortingOrder"); }
            var layerName = VfxTargets.Get(p, "sortingLayerName");
            if (layerName != null) { renderer.sortingLayerName = layerName.ToString(); changes.Add("sortingLayerName"); }
            var layerId = VfxTargets.Get(p, "sortingLayerID");
            if (layerId != null) { renderer.sortingLayerID = VfxValues.Int(layerId); changes.Add("sortingLayerID"); }
            var layerMask = VfxTargets.Get(p, "renderingLayerMask");
            if (layerMask != null) { renderer.renderingLayerMask = (uint)Convert.ToInt64(layerMask.ToString()); changes.Add("renderingLayerMask"); }
        }

        /// <summary>width (start and end), startWidth, endWidth, widthCurve, widthMultiplier.</summary>
        public static void ApplyWidth(JObject p, List<string> changes, Action<float> start, Action<float> end, Action<AnimationCurve> curve, Action<float> multiplier)
        {
            var width = VfxTargets.Get(p, "width");
            if (width != null)
            {
                start(VfxValues.Float(width));
                end(VfxValues.Float(width));
                changes.Add("width");
            }
            var startWidth = VfxTargets.Get(p, "startWidth");
            if (startWidth != null) { start(VfxValues.Float(startWidth)); changes.Add("startWidth"); }
            var endWidth = VfxTargets.Get(p, "endWidth");
            if (endWidth != null) { end(VfxValues.Float(endWidth)); changes.Add("endWidth"); }
            var widthCurve = VfxTargets.Get(p, "widthCurve");
            if (widthCurve != null) { curve(VfxValues.CurveOf(widthCurve, 1f)); changes.Add("widthCurve"); }
            var widthMultiplier = VfxTargets.Get(p, "widthMultiplier");
            if (widthMultiplier != null) { multiplier(VfxValues.Float(widthMultiplier)); changes.Add("widthMultiplier"); }
        }

        /// <summary>color (start and end; a trail's end fades to alpha 0), startColor, endColor, gradient.</summary>
        public static void ApplyColor(JObject p, List<string> changes, Action<Color> start, Action<Color> end, Action<Gradient> gradient, bool fadeEndAlpha)
        {
            var color = VfxTargets.Get(p, "color");
            if (color != null)
            {
                var value = VfxValues.ColorOf(color);
                start(value);
                end(fadeEndAlpha ? new Color(value.r, value.g, value.b, 0f) : value);
                changes.Add("color");
            }
            var startColor = VfxTargets.Get(p, "startColor");
            if (startColor != null) { start(VfxValues.ColorOf(startColor)); changes.Add("startColor"); }
            var endColor = VfxTargets.Get(p, "endColor");
            if (endColor != null) { end(VfxValues.ColorOf(endColor)); changes.Add("endColor"); }
            var gradientToken = VfxTargets.Get(p, "gradient");
            if (gradientToken != null) { gradient(VfxValues.GradientOf(gradientToken)); changes.Add("gradient"); }
        }

        /// <summary>A line or trail's loop (lines only), useWorldSpace (lines only), numCornerVertices, numCapVertices, alignment, textureMode, generateLightingData.</summary>
        public static void ApplyLineTrail(JObject p, List<string> changes, Action<bool> loop, Action<bool> useWorldSpace,
            Action<int> corners, Action<int> caps, Action<LineAlignment> alignment, Action<LineTextureMode> textureMode, Action<bool> lighting)
        {
            var loopToken = VfxTargets.Get(p, "loop");
            if (loopToken != null && loop != null) { loop(VfxValues.Bool(loopToken)); changes.Add("loop"); }
            var world = VfxTargets.Get(p, "useWorldSpace");
            if (world != null && useWorldSpace != null) { useWorldSpace(VfxValues.Bool(world)); changes.Add("useWorldSpace"); }
            var cornerToken = VfxTargets.Get(p, "numCornerVertices");
            if (cornerToken != null) { corners(VfxValues.Int(cornerToken)); changes.Add("numCornerVertices"); }
            var capToken = VfxTargets.Get(p, "numCapVertices");
            if (capToken != null) { caps(VfxValues.Int(capToken)); changes.Add("numCapVertices"); }
            if (TryEnum<LineAlignment>(p, "alignment", out var align)) { alignment(align); changes.Add("alignment"); }
            if (TryEnum<LineTextureMode>(p, "textureMode", out var mode)) { textureMode(mode); changes.Add("textureMode"); }
            var lightingToken = VfxTargets.Get(p, "generateLightingData");
            if (lightingToken != null) { lighting(VfxValues.Bool(lightingToken)); changes.Add("generateLightingData"); }
        }

        /// <summary>The renderer fields shared by every get-info reply, in the order the clients read them.</summary>
        public static void AddCommonInfo(JObject info, Renderer renderer)
        {
            info["shadowCastingMode"] = renderer.shadowCastingMode.ToString();
            info["receiveShadows"] = renderer.receiveShadows;
            info["lightProbeUsage"] = renderer.lightProbeUsage.ToString();
            info["reflectionProbeUsage"] = renderer.reflectionProbeUsage.ToString();
            info["sortingOrder"] = renderer.sortingOrder;
            info["sortingLayerName"] = renderer.sortingLayerName;
            info["renderingLayerMask"] = renderer.renderingLayerMask;
        }

        /// <summary>A name or null as the JSON token a reply carries (null stays a JSON null, so the key is still there).</summary>
        public static JToken NameOrNull(UnityEngine.Object value) => value == null ? JValue.CreateNull() : new JValue(value.name);

        /// <summary>An enum named by a param, in any case; false when the param is absent or names no member (the setter then skips it).</summary>
        public static bool TryEnum<TEnum>(JObject p, string key, out TEnum value) where TEnum : struct
        {
            value = default;
            var token = VfxTargets.Get(p, key);
            return token != null && Enum.TryParse(token.ToString(), true, out value);
        }

        private static bool IsUsable(Material material)
        {
            var shader = material.shader;
            if (shader == null) return false;
            if (shader.name.IndexOf("InternalErrorShader", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return shader.isSupported;
        }

        private static bool IsForAnotherPipeline(Material material)
        {
            if (PipelineName() == "BuiltIn") return false;
            var name = material.shader.name;
            foreach (var prefix in BuiltInOnlyPrefixes)
            {
                if (name.StartsWith(prefix, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static string PipelineName()
        {
            var asset = GraphicsSettings.currentRenderPipeline;
            if (asset == null) return "BuiltIn";
            var type = asset.GetType().Name;
            if (type.IndexOf("Universal", StringComparison.OrdinalIgnoreCase) >= 0) return "Universal";
            if (type.IndexOf("HDRender", StringComparison.OrdinalIgnoreCase) >= 0 || type.IndexOf("HighDefinition", StringComparison.OrdinalIgnoreCase) >= 0) return "HighDefinition";
            return "Custom";
        }

        private static string[] ShaderNamesFor(string pipeline, bool particles)
        {
            switch (pipeline)
            {
                case "Universal": return particles ? UrpParticleShaders : UrpLineShaders;
                case "HighDefinition": return HdrpShaders;
                default: return BuiltInFallbackShaders;
            }
        }

        private static Shader FindShader(string[] names)
        {
            foreach (var name in names)
            {
                var shader = Shader.Find(name);
                if (shader != null) return shader;
            }
            return Shader.Find("Unlit/Color");
        }
    }
}
