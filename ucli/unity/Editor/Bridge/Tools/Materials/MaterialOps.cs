using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `mat create|set-material-shader-property|set-material-color|color|assign-material-to-renderer|set-renderer-color|
    /// get-material-info`. A change marks the material dirty and records Undo; nothing saves other assets.
    /// </summary>
    internal static class MaterialOps
    {
        public const string DefaultShader = "Standard";
        public const string ModePropertyBlock = "property_block";
        public const string ModeShared = "shared";
        public const string ModeInstance = "instance";
        public const string ModeCreateUnique = "create_unique";
        private const string NoDefaultShader = "No shader for a new material: the render pipeline has no default material and 'Standard' is missing.";

        /// <summary>`materialPath`, `shader` (name or asset path, default Standard), `color`, `property` (the color's property), `properties` -> a new material asset.</summary>
        public static UcliToolResult Create(JObject p)
        {
            if (!TryPath(p, out var path, out var failure)) return failure;
            var shaderName = ParamReader.TextOf(p, "shader") ?? DefaultShader;
            var properties = ParamReader.Structured(p, "properties");
            if (properties != null && !(properties is JObject)) return UcliToolResult.Fail("Invalid JSON in properties: expected an object.");
            var shader = ResolveShader(shaderName);
            if (shader == null) return UcliToolResult.Fail($"Could not find shader: {shaderName}");
            if (AssetDatabase.LoadAssetAtPath<Material>(path) != null) return UcliToolResult.Fail($"Material already exists at {path}");

            var material = new Material(shader);
            var owned = false;
            try
            {
                var failed = ApplyCreationColor(material, p, properties as JObject);
                if (failed != null) return failed;
                AssetPaths.EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
                AssetDatabase.CreateAsset(material, path);
                owned = true;
                if (properties != null) MaterialProperties.Apply(material, (JObject)properties);
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssetIfDirty(material);
                return UcliToolResult.Ok(null, $"Created material at {path} with shader {shaderName}");
            }
            finally
            {
                if (!owned) UnityEngine.Object.DestroyImmediate(material);
            }
        }

        /// <summary>`materialPath`, `property`, `value` -> one shader property set (a number, bool, color or vector array, texture path or `{find}`).</summary>
        public static UcliToolResult SetShaderProperty(JObject p)
        {
            var property = ParamReader.TextOf(p, "property");
            var value = ParamReader.Token(p, "value");
            if (string.IsNullOrEmpty(ParamReader.TextOf(p, "materialPath")) || string.IsNullOrEmpty(property) || value == null)
            {
                return UcliToolResult.Fail("materialPath, property, and value are required");
            }
            if (!TryMaterial(p, out var material, out var path, out var failure)) return failure;

            Undo.RecordObject(material, "Set Material Property");
            property = MaterialNames.Resolve(material, property);
            if (value is JObject reference && TextureReference.TryResolve(reference, out var texture) && material.HasProperty(property))
            {
                material.SetTexture(property, texture);
                EditorUtility.SetDirty(material);
                return UcliToolResult.Ok(null, $"Set texture property {property} on {material.name}");
            }
            if (!MaterialShaders.TrySetProperty(material, property, value, out var error))
            {
                return UcliToolResult.Fail("Failed to set property " + property + ". Value format might be unsupported or texture not found." + (error == null ? "" : " " + error));
            }
            EditorUtility.SetDirty(material);
            return UcliToolResult.Ok(null, $"Set property {property} on {material.name}");
        }

        /// <summary>`materialPath`, `color`, `property` (else `_BaseColor`, then `_Color`) -> the material's color set.</summary>
        public static UcliToolResult SetColor(JObject p)
        {
            var colorToken = ParamReader.Token(p, "color");
            if (string.IsNullOrEmpty(ParamReader.TextOf(p, "materialPath")) || colorToken == null) return UcliToolResult.Fail("materialPath and color are required");
            if (!TryMaterial(p, out var material, out var path, out var failure)) return failure;
            if (!ColorParsing.TryParse(colorToken, out var color, out var colorError)) return UcliToolResult.Fail($"Invalid color format: {colorError}");

            var property = ParamReader.TextOf(p, "property");
            if (string.IsNullOrEmpty(property))
            {
                property = material.HasProperty("_BaseColor") ? "_BaseColor" : material.HasProperty("_Color") ? "_Color" : null;
            }
            else if (!material.HasProperty(property))
            {
                property = null;
            }
            if (property == null) return UcliToolResult.Fail("Could not find suitable color property (_BaseColor or _Color) or specified property does not exist.");

            Undo.RecordObject(material, "Set Material Color");
            material.SetColor(property, color);
            EditorUtility.SetDirty(material);
            return UcliToolResult.Ok(null, $"Set color on {property}");
        }

        /// <summary>`target`, `searchMethod`, `materialPath`, `slot` -> the renderer's shared material in that slot replaced.</summary>
        public static UcliToolResult AssignToRenderer(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            if (string.IsNullOrEmpty(target) || string.IsNullOrEmpty(ParamReader.TextOf(p, "materialPath"))) return UcliToolResult.Fail("target and materialPath are required");
            var slot = ParamReader.IntOf(p, "slot") ?? 0;
            if (!TryRenderer(target, ParamReader.TextOf(p, "searchMethod"), out var go, out var renderer, out var failure)) return failure;
            if (!TryMaterial(p, out var material, out var path, out failure, "Could not find material: ")) return failure;

            var shared = renderer.sharedMaterials;
            if (slot < 0 || slot >= shared.Length) return UcliToolResult.Fail($"Slot {slot} out of bounds (count: {shared.Length})");
            Undo.RecordObject(renderer, "Assign Material");
            shared[slot] = material;
            renderer.sharedMaterials = shared;
            EditorUtility.SetDirty(renderer);
            return UcliToolResult.Ok(null, $"Assigned material {material.name} to {go.name} slot {slot}");
        }

        /// <summary>`target`, `searchMethod`, `color`, `slot`, `mode` (property_block, shared, instance, create_unique) -> a renderer's color.</summary>
        public static UcliToolResult SetRendererColor(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            if (string.IsNullOrEmpty(target)) return UcliToolResult.Fail("Required parameter 'target' is missing or empty.");
            var colorToken = ParamReader.Token(p, "color");
            if (colorToken == null) return UcliToolResult.Fail("'color' parameter is required.");
            var slot = ParamReader.IntOf(p, "slot") ?? 0;
            var mode = ParamReader.TextOf(p, "mode") ?? ModePropertyBlock;
            if (!ColorParsing.TryParse(colorToken, out var color, out var colorError)) return UcliToolResult.Fail($"Invalid color format: {colorError}");
            if (!TryRenderer(target, ParamReader.TextOf(p, "searchMethod"), out var go, out var renderer, out var failure)) return failure;

            if (renderer.sharedMaterial == null)
            {
                var fallback = NewDefaultMaterial();
                if (fallback == null) return UcliToolResult.Fail(NoDefaultShader);
                Undo.RegisterCreatedObjectUndo(fallback, "Create default material");
                Undo.RecordObject(renderer, "Assign default material");
                renderer.sharedMaterial = fallback;
            }
            switch (mode)
            {
                case ModePropertyBlock: return ColorByPropertyBlock(renderer, color, slot);
                case ModeShared: return ColorSharedMaterial(renderer, color, slot);
                case ModeInstance: return ColorInstanceMaterial(renderer, color, slot);
                case ModeCreateUnique: return ColorUniqueMaterial(renderer, go, color, slot);
                default: return UcliToolResult.Fail($"Unknown mode: {mode}");
            }
        }

        /// <summary>`materialPath` -> `{material, shader, properties:[{name, type, description, value}]}` in the shader's own order.</summary>
        public static UcliToolResult Info(JObject p)
        {
            if (string.IsNullOrEmpty(ParamReader.TextOf(p, "materialPath"))) return UcliToolResult.Fail("materialPath is required");
            if (!TryMaterial(p, out var material, out var path, out var failure)) return failure;
            var shader = material.shader;
            var properties = new JArray();
            for (var i = 0; i < shader.GetPropertyCount(); i++) properties.Add(Describe(material, shader, i));
            return UcliToolResult.Ok(new JObject
            {
                ["material"] = material.name,
                ["shader"] = shader.name,
                ["properties"] = properties,
            }, $"Retrieved material info for {material.name}");
        }

        private static JObject Describe(Material material, Shader shader, int index)
        {
            var name = shader.GetPropertyName(index);
            return new JObject
            {
                ["name"] = name,
                ["type"] = ShaderPropertyTypes.Name(shader, index),
                ["description"] = shader.GetPropertyDescription(index),
                ["value"] = ShaderPropertyTypes.CurrentValue(material, shader, index),
            };
        }

        private static UcliToolResult ApplyCreationColor(Material material, JObject p, JObject properties)
        {
            var colorToken = ParamReader.Token(p, "color");
            if (colorToken == null) return null;
            var colorProperty = ParamReader.TextOf(p, "property");
            var propertiesSetIt = properties != null
                && (!string.IsNullOrEmpty(colorProperty)
                    ? properties.ContainsKey(colorProperty)
                    : properties.ContainsKey("_BaseColor") || properties.ContainsKey("_Color"));
            if (propertiesSetIt) return null;
            if (!ColorParsing.TryParse(colorToken, out var color, out var error)) return UcliToolResult.Fail($"Invalid color format: {error}");
            var target = !string.IsNullOrEmpty(colorProperty) ? colorProperty : material.HasProperty("_BaseColor") ? "_BaseColor" : material.HasProperty("_Color") ? "_Color" : null;
            if (target == null) return UcliToolResult.Fail("Could not find suitable color property (_BaseColor or _Color) on this material's shader.");
            if (!material.HasProperty(target)) return UcliToolResult.Fail($"Specified color property '{colorProperty}' does not exist on this material.");
            material.SetColor(target, color);
            return null;
        }

        /// <summary>The shader asked for; `Standard` stands for the render pipeline's default shader when the project uses a scriptable pipeline.</summary>
        private static Shader ResolveShader(string name)
        {
            var pipelineDefault = name.Equals(DefaultShader, StringComparison.OrdinalIgnoreCase) && UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null;
            return MaterialShaders.Resolve(pipelineDefault ? null : name);
        }

        private static bool TryPath(JObject p, out string path, out UcliToolResult failure)
        {
            path = null;
            failure = null;
            var raw = ParamReader.TextOf(p, "materialPath");
            if (string.IsNullOrEmpty(raw))
            {
                failure = UcliToolResult.Fail("materialPath is required");
                return false;
            }
            if (!AssetPaths.TryNormalize(raw, out path))
            {
                failure = UcliToolResult.Fail(AssetPaths.Refusal(raw, $"Invalid path '{raw}': contains traversal sequences."));
                return false;
            }
            if (!path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) path += ".mat";
            return true;
        }

        private static bool TryMaterial(JObject p, out Material material, out string path, out UcliToolResult failure, string notFound = "Could not find material at path: ")
        {
            material = null;
            if (!TryPath(p, out path, out failure)) return false;
            material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return true;
            failure = UcliToolResult.Fail(notFound + path);
            return false;
        }

        private static bool TryRenderer(string target, string method, out GameObject go, out Renderer renderer, out UcliToolResult failure)
        {
            renderer = null;
            failure = null;
            go = TargetResolver.FindTarget(target, method);
            if (go == null)
            {
                failure = UcliToolResult.Fail($"Could not find target GameObject: {target}");
                return false;
            }
            renderer = go.GetComponent<Renderer>();
            if (renderer != null) return true;
            failure = UcliToolResult.Fail($"GameObject {go.name} has no Renderer component");
            return false;
        }

        private static UcliToolResult ColorByPropertyBlock(Renderer renderer, Color color, int slot)
        {
            var materials = renderer.sharedMaterials;
            if (slot < 0 || slot >= materials.Length) return UcliToolResult.Fail($"Slot {slot} out of bounds (count: {materials.Length})");
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block, slot);
            SetColorProperties(materials[slot], color, (name, value) => block.SetColor(name, value));
            Undo.RecordObject(renderer, "Set Renderer Color");
            renderer.SetPropertyBlock(block, slot);
            EditorUtility.SetDirty(renderer);
            return UcliToolResult.Ok(null, $"Set renderer color (PropertyBlock) on slot {slot}");
        }

        private static UcliToolResult ColorSharedMaterial(Renderer renderer, Color color, int slot)
        {
            var materials = renderer.sharedMaterials;
            if (slot < 0 || slot >= materials.Length) return UcliToolResult.Fail("Invalid slot");
            if (materials[slot] == null) return UcliToolResult.Fail($"No material in slot {slot}");
            Undo.RecordObject(materials[slot], "Set Material Color");
            SetColorProperties(materials[slot], color, (name, value) => materials[slot].SetColor(name, value));
            EditorUtility.SetDirty(materials[slot]);
            return UcliToolResult.Ok(null, "Set shared material color");
        }

        /// <summary>
        /// The slot gets a material of its own. In Play mode that is Unity's per-renderer instance; in edit mode
        /// `renderer.materials` would leak instances into the scene, so the copy is made here and assigned with undo.
        /// </summary>
        private static UcliToolResult ColorInstanceMaterial(Renderer renderer, Color color, int slot)
        {
            var materials = Application.isPlaying ? renderer.materials : renderer.sharedMaterials;
            if (slot < 0 || slot >= materials.Length) return UcliToolResult.Fail("Invalid slot");
            if (materials[slot] == null) return UcliToolResult.Fail($"No material in slot {slot}");
            if (!Application.isPlaying)
            {
                var copy = new Material(materials[slot]) { name = materials[slot].name + " (Instance)" };
                Undo.RegisterCreatedObjectUndo(copy, "Create material instance");
                Undo.RecordObject(renderer, "Assign material instance");
                materials[slot] = copy;
                renderer.sharedMaterials = materials;
                EditorUtility.SetDirty(renderer);
            }
            SetColorProperties(materials[slot], color, (name, value) => materials[slot].SetColor(name, value));
            return UcliToolResult.Ok(new JObject { ["warning"] = "Material instance created; Undo cannot fully revert instantiation." }, "Set instance material color");
        }

        private static UcliToolResult ColorUniqueMaterial(Renderer renderer, GameObject go, Color color, int slot)
        {
            var scene = go.scene;
            var folder = scene.IsValid() && !string.IsNullOrEmpty(scene.path) && scene.path.StartsWith("Assets/")
                ? Path.GetDirectoryName(scene.path).Replace('\\', '/') + "/Materials"
                : "Assets/Materials";
            var path = $"{folder}/{go.name.Replace(" ", "_")}_{StableKey(go)}_mat.mat";
            if (!AssetPaths.TryNormalize(path, out path)) return UcliToolResult.Fail($"Invalid GameObject name '{go.name}' — cannot build a safe material path.");
            var shared = renderer.sharedMaterials;
            if (slot < 0 || slot >= shared.Length) return UcliToolResult.Fail($"Slot {slot} out of bounds (count: {shared.Length})");

            AssetPaths.EnsureFolder(folder);
            var unique = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (unique == null)
            {
                unique = NewDefaultMaterial();
                if (unique == null) return UcliToolResult.Fail(NoDefaultShader);
                SetColorProperties(unique, color, (name, value) => unique.SetColor(name, value));
                AssetDatabase.CreateAsset(unique, path);
            }
            else
            {
                Undo.RecordObject(unique, "Update unique material color");
                SetColorProperties(unique, color, (name, value) => unique.SetColor(name, value));
            }
            EditorUtility.SetDirty(unique);
            AssetDatabase.SaveAssetIfDirty(unique);

            Undo.RecordObject(renderer, "Assign unique material");
            shared[slot] = unique;
            renderer.sharedMaterials = shared;
            EditorUtility.SetDirty(renderer);
            return UcliToolResult.Ok(new JObject { ["materialPath"] = path }, $"Created unique material at {path} and assigned to {go.name}");
        }

        /// <summary>A material with the pipeline's default shader (or Standard); null when there is no such shader.</summary>
        private static Material NewDefaultMaterial()
        {
            var shader = MaterialShaders.Resolve(null);
            return shader == null ? null : new Material(shader);
        }

        /// <summary>
        /// The same eight hex digits for the same object in every Editor session: a hash of its scene's path and its
        /// hierarchy path with sibling indices (two same-named siblings differ).
        /// </summary>
        internal static string StableKey(GameObject go)
        {
            var path = new StringBuilder();
            for (var node = go.transform; node != null; node = node.parent) path.Insert(0, "/" + node.name + "[" + node.GetSiblingIndex() + "]");
            path.Insert(0, go.scene.path);
            using (var sha = SHA1.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToString()));
                return BitConverter.ToString(hash, 0, 4).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        /// <summary>Writes the color to the material's `_BaseColor` and `_Color` (those it has; both when it has neither).</summary>
        private static void SetColorProperties(Material material, Color color, Action<string, Color> write)
        {
            var wrote = false;
            foreach (var name in new[] { "_BaseColor", "_Color" })
            {
                if (material == null || !material.HasProperty(name)) continue;
                write(name, color);
                wrote = true;
            }
            if (wrote) return;
            write("_BaseColor", color);
            write("_Color", color);
        }
    }
}
