using System;
using System.Collections;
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
    /// `gfx feature-*`: the renderer features of a URP renderer (the pipeline asset's default renderer, or `renderer_index`).
    /// URP's types are reached by reflection; the feature list is edited through the renderer asset's serialized
    /// `m_RendererFeatures` / `m_RendererFeatureMap`, each feature being a sub-asset of the renderer. Changes are saved.
    /// </summary>
    internal static class RendererFeatureOps
    {
        private const string UrpAssembly = "Unity.RenderPipelines.Universal.Runtime";
        private const string FeaturesField = "m_RendererFeatures";
        private const string FeatureMapField = "m_RendererFeatureMap";
        private static readonly string[] HiddenFields = { "m_Script", "m_ObjectHideFlags", "m_Name" };

        private static Type FeatureType => OptionalPackage.Find("UnityEngine.Rendering.Universal.ScriptableRendererFeature", UrpAssembly);

        private static Type UrpAssetType => OptionalPackage.Find("UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset", UrpAssembly);

        /// <summary>`renderer_index` -> `{rendererDataName, features: [{index, name, type, isActive, properties}]}`.</summary>
        public static UcliToolResult List(JObject p)
        {
            if (!TryRenderer(p, "gfx feature-list", out var renderer, out var failure)) return failure;
            var features = new JArray();
            var list = Features(renderer);
            for (var i = 0; i < list.Count; i++)
            {
                if (!(list[i] is ScriptableObject feature) || feature == null) continue;
                features.Add(new JObject
                {
                    ["index"] = i,
                    ["name"] = feature.name,
                    ["type"] = feature.GetType().Name,
                    ["isActive"] = feature.GetType().GetProperty("isActive", BindingFlags.Public | BindingFlags.Instance)?.GetValue(feature) as bool? ?? true,
                    ["properties"] = Properties(feature),
                });
            }
            var data = new JObject { ["rendererDataName"] = renderer.name, ["features"] = features };
            return UcliToolResult.Ok(data, $"Found {features.Count} renderer feature(s).");
        }

        /// <summary>`type` (a feature class name or its start), `name`, `material`, `properties`, `renderer_index`.</summary>
        public static UcliToolResult Add(JObject p)
        {
            var typeName = ParamReader.TextOf(p, "type");
            if (!TryRenderer(p, "gfx feature-add", out var renderer, out var failure)) return failure;
            if (string.IsNullOrEmpty(typeName)) return UcliToolResult.Fail("'type' parameter required (e.g., 'FullScreenPassRendererFeature', 'RenderObjects').");
            var type = ResolveFeatureType(typeName);
            if (type == null)
            {
                return UcliToolResult.Fail($"Feature type '{typeName}' not found. Available: {string.Join(", ", AvailableFeatureTypes().Select(t => t.Name))}");
            }
            var feature = ScriptableObject.CreateInstance(type);
            var name = ParamReader.TextOf(p, "name") ?? type.Name;
            feature.name = name;
            Undo.RecordObject(renderer, "Add Renderer Feature");
            AssetDatabase.AddObjectToAsset(feature, renderer);
            using (var so = new SerializedObject(renderer))
            {
                var features = so.FindProperty(FeaturesField);
                if (features != null)
                {
                    features.arraySize++;
                    features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
                }
                var map = so.FindProperty(FeatureMapField);
                if (map != null)
                {
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);
                    map.arraySize++;
                    map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                }
                so.ApplyModifiedProperties();
            }
            if (ParamReader.Structured(p, "properties") is JObject properties) Apply(feature, properties);
            var material = ParamReader.TextOf(p, "material");
            if (!string.IsNullOrEmpty(material)) SetMaterial(feature, material);
            Save(renderer);
            var data = new JObject { ["name"] = name, ["type"] = type.Name, ["instanceId"] = ObjectIds.Of(feature) };
            return UcliToolResult.Ok(data, $"Added renderer feature '{name}' ({type.Name}).");
        }

        /// <summary>`index` or `name` (a feature's name or type), `renderer_index`.</summary>
        public static UcliToolResult Remove(JObject p)
        {
            if (!TryFeature(p, "gfx feature-remove", "remove", out var renderer, out var index, out var feature, out var failure)) return failure;
            var name = feature != null ? feature.name : "Unknown";
            Undo.RecordObject(renderer, "Remove Renderer Feature");
            using (var so = new SerializedObject(renderer))
            {
                var features = so.FindProperty(FeaturesField);
                if (features != null && index < features.arraySize)
                {
                    features.GetArrayElementAtIndex(index).objectReferenceValue = null;
                    features.DeleteArrayElementAtIndex(index);
                }
                var map = so.FindProperty(FeatureMapField);
                if (map != null && index < map.arraySize) map.DeleteArrayElementAtIndex(index);
                so.ApplyModifiedProperties();
            }
            if (feature != null) AssetDatabase.RemoveObjectFromAsset(feature);
            Save(renderer);
            return UcliToolResult.Ok(null, $"Removed renderer feature '{name}' at index {index}.");
        }

        /// <summary>`index` or `name`, `properties` (or `settings`) = `{field: value}`; a field is looked up as given, then under `settings.`.</summary>
        public static UcliToolResult Configure(JObject p)
        {
            var properties = (ParamReader.Structured(p, "properties") ?? ParamReader.Structured(p, "settings")) as JObject;
            if (!TryFeature(p, "gfx feature-configure", "configure", out var renderer, out var index, out var feature, out var failure)) return failure;
            if (properties == null) return UcliToolResult.Fail("'properties' (or 'settings') dict is required.");
            if (feature == null) return UcliToolResult.Fail($"Feature at index {index} is null.");
            Undo.RecordObject(feature, "Configure Renderer Feature");
            var (changed, failed) = Apply(feature, properties);
            EditorUtility.SetDirty(feature);
            Save(renderer);
            var data = new JObject { ["changed"] = JsonValues.Strings(changed), ["failed"] = JsonValues.Strings(failed) };
            return UcliToolResult.Ok(data, $"Configured '{feature.name}': {changed.Count} set, {failed.Count} failed.");
        }

        /// <summary>`index` or `name`, `active` (default true).</summary>
        public static UcliToolResult Toggle(JObject p)
        {
            if (!TryFeature(p, "gfx feature-toggle", "toggle", out var renderer, out var index, out var feature, out var failure)) return failure;
            if (feature == null) return UcliToolResult.Fail($"Feature at index {index} is null.");
            var setActive = feature.GetType().GetMethod("SetActive", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(bool) }, null);
            if (setActive == null) return UcliToolResult.Fail("SetActive method not found on feature.");
            var active = GraphicsJson.BoolOf(ParamReader.Token(p, "active")) ?? true;
            Undo.RecordObject(feature, "Toggle Renderer Feature");
            setActive.Invoke(feature, new object[] { active });
            EditorUtility.SetDirty(feature);
            Save(renderer);
            return UcliToolResult.Ok(null, $"Feature '{feature.name}' {(active ? "enabled" : "disabled")}.");
        }

        /// <summary>`order` = the current indices in their new order (each index once).</summary>
        public static UcliToolResult Reorder(JObject p)
        {
            var order = ParamReader.Strings(p, "order");
            if (!TryRenderer(p, "gfx feature-reorder", out var renderer, out var failure)) return failure;
            if (order.Length == 0) return UcliToolResult.Fail("'order' parameter required (array of indices, e.g. [2, 0, 1]).");
            var count = Features(renderer).Count;
            if (count == 0) return UcliToolResult.Fail("No renderer features to reorder.");
            var indices = new List<int>();
            foreach (var item in order)
            {
                if (!int.TryParse(item, out var index)) return UcliToolResult.Fail($"Order entry '{item}' is not an index.");
                indices.Add(index);
            }
            if (indices.Count != count) return UcliToolResult.Fail($"Order array length ({indices.Count}) must match feature count ({count}).");
            if (!indices.OrderBy(i => i).SequenceEqual(Enumerable.Range(0, count))) return UcliToolResult.Fail("Order array must contain each index exactly once (0 to N-1).");
            Undo.RecordObject(renderer, "Reorder Renderer Features");
            using (var so = new SerializedObject(renderer))
            {
                var features = so.FindProperty(FeaturesField);
                if (features == null) return UcliToolResult.Fail($"{FeaturesField} property not found.");
                var current = Enumerable.Range(0, count).Select(i => features.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
                for (var i = 0; i < count; i++) features.GetArrayElementAtIndex(i).objectReferenceValue = current[indices[i]];
                var map = so.FindProperty(FeatureMapField);
                if (map != null && map.arraySize == count)
                {
                    var ids = Enumerable.Range(0, count).Select(i => map.GetArrayElementAtIndex(i).longValue).ToArray();
                    for (var i = 0; i < count; i++) map.GetArrayElementAtIndex(i).longValue = ids[indices[i]];
                }
                so.ApplyModifiedProperties();
            }
            Save(renderer);
            return UcliToolResult.Ok(null, $"Reordered {count} renderer features.");
        }

        private static bool TryRenderer(JObject p, string command, out ScriptableObject renderer, out UcliToolResult failure)
        {
            renderer = null;
            failure = null;
            if (RenderPipelines.Active != PipelineKind.Universal)
            {
                failure = RenderPipelines.NotSupported(command, "renderer features need URP");
                return false;
            }
            if (FeatureType == null || UrpAssetType == null)
            {
                failure = RenderPipelines.NeedsPackage(RenderPipelines.UniversalPackage);
                return false;
            }
            var asset = GraphicsSettings.currentRenderPipeline;
            using (var so = new SerializedObject(asset))
            {
                var list = so.FindProperty("m_RendererDataList");
                var index = ParamReader.IntOf(p, "renderer_index") ?? so.FindProperty("m_DefaultRendererIndex")?.intValue ?? 0;
                if (list != null && index >= 0 && index < list.arraySize) renderer = list.GetArrayElementAtIndex(index).objectReferenceValue as ScriptableObject;
            }
            if (renderer == null) failure = UcliToolResult.Fail("Could not find URP ScriptableRendererData. Ensure URP is active.");
            return renderer != null;
        }

        private static bool TryFeature(JObject p, string command, string verb, out ScriptableObject renderer, out int index, out ScriptableObject feature,
            out UcliToolResult failure)
        {
            index = -1;
            feature = null;
            if (!TryRenderer(p, command, out renderer, out failure)) return false;
            var list = Features(renderer);
            if (list.Count == 0)
            {
                failure = UcliToolResult.Fail($"No renderer features to {verb}.");
                return false;
            }
            index = IndexOf(list, ParamReader.IntOf(p, "index"), ParamReader.TextOf(p, "name"));
            if (index < 0)
            {
                failure = UcliToolResult.Fail($"Feature not found. Specify 'index' (0-{list.Count - 1}) or 'name'.");
                return false;
            }
            feature = list[index] as ScriptableObject;
            return true;
        }

        private static IList Features(ScriptableObject renderer) =>
            renderer.GetType().GetProperty("rendererFeatures", BindingFlags.Public | BindingFlags.Instance)?.GetValue(renderer) as IList ?? new List<object>();

        private static int IndexOf(IList features, int? index, string name)
        {
            if (index.HasValue && index.Value >= 0 && index.Value < features.Count) return index.Value;
            if (string.IsNullOrEmpty(name)) return -1;
            for (var i = 0; i < features.Count; i++)
            {
                if (IsNamed(features[i] as ScriptableObject, name)) return i;
            }
            return -1;
        }

        /// <summary>A live feature whose asset name or class name is <paramref name="name"/>, ignoring case.</summary>
        private static bool IsNamed(ScriptableObject feature, string name)
        {
            if (feature == null) return false;
            var names = new[] { feature.name, feature.GetType().Name };
            return names.Any(candidate => string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase));
        }

        private static Type ResolveFeatureType(string name)
        {
            var types = TypeCache.GetTypesDerivedFrom(FeatureType).Where(type => !type.IsAbstract).ToList();
            return types.FirstOrDefault(type => string.Equals(type.Name, name, StringComparison.OrdinalIgnoreCase))
                   ?? types.FirstOrDefault(type => type.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
        }

        private static List<Type> AvailableFeatureTypes() =>
            TypeCache.GetTypesDerivedFrom(FeatureType).Where(type => !type.IsAbstract && !type.IsGenericType)
                .OrderBy(type => type.Name, StringComparer.CurrentCulture).ToList();

        /// <summary>A feature's visible top-level serialized fields (not the script, hide flags or name).</summary>
        private static JObject Properties(ScriptableObject feature)
        {
            var values = new JObject();
            using (var so = new SerializedObject(feature))
            {
                var property = so.GetIterator();
                for (var more = property.NextVisible(true); more; more = property.NextVisible(false))
                {
                    if (Array.IndexOf(HiddenFields, property.name) >= 0) continue;
                    values[property.name] = SerializedFieldValues.Read(property);
                }
            }
            return values;
        }

        private static (List<string> changed, List<string> failed) Apply(ScriptableObject feature, JObject properties)
        {
            var result = (changed: new List<string>(), failed: new List<string>());
            using (var serialized = new SerializedObject(feature))
            {
                foreach (var entry in properties.Properties())
                {
                    // A feature's options sit on the feature itself or under its `settings` struct.
                    var property = serialized.FindProperty(entry.Name) ?? serialized.FindProperty("settings." + entry.Name);
                    var written = property != null && SerializedFieldValues.TryWrite(property, entry.Value);
                    (written ? result.changed : result.failed).Add(entry.Name);
                }
                serialized.ApplyModifiedProperties();
            }
            return result;
        }

        private static void SetMaterial(ScriptableObject feature, string path)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null) return;
            using (var so = new SerializedObject(feature))
            {
                var property = so.FindProperty("m_PassMaterial") ?? so.FindProperty("passMaterial");
                if (property == null || property.propertyType != SerializedPropertyType.ObjectReference) return;
                property.objectReferenceValue = material;
                so.ApplyModifiedProperties();
            }
        }

        private static void Save(ScriptableObject renderer)
        {
            EditorUtility.SetDirty(renderer);
            AssetDatabase.SaveAssetIfDirty(renderer);
        }
    }
}
