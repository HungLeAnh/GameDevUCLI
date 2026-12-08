using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
#if UNITY_6000_0_OR_NEWER
using Material3D = UnityEngine.PhysicsMaterial;
using Combine3D = UnityEngine.PhysicsMaterialCombine;
#else
using Material3D = UnityEngine.PhysicMaterial;
using Combine3D = UnityEngine.PhysicMaterialCombine;
#endif

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `phys create-physics-material|configure-physics-material|assign-physics-material`: 3D materials (`.physicMaterial`)
    /// and 2D ones (`.physicsMaterial2D`). Create and configure save the material asset; assign records Undo on the collider.
    /// </summary>
    internal static class PhysicsMaterialOps
    {
        public const string DefaultFolder = "Assets/Physics Materials";
        public const string Extension3D = ".physicMaterial";
        public const string Extension2D = ".physicsMaterial2D";

        private const string CombineValues = "Average, Minimum, Maximum, Multiply";

        private static readonly string[] Keys3D = { "dynamicfriction", "staticfriction", "bounciness", "frictioncombine", "bouncecombine" };
        private static readonly string[] Keys2D = { "friction", "bounciness" };

        /// <summary>`name`, `path` (folder, default Assets/Physics Materials), `dimension`, and the material's values -> a new material asset.</summary>
        public static UcliToolResult Create(JObject p)
        {
            var dimension = PhysicsParams.Dimension(p);
            var name = ParamReader.TextOf(p, "name");
            if (string.IsNullOrEmpty(name)) return UcliToolResult.Fail("'name' parameter is required.");
            if (!AssetPaths.TryNormalize(ParamReader.TextOf(p, "path") ?? DefaultFolder, out var folder)) return UcliToolResult.Fail("Invalid folder path.");
            folder = folder.TrimEnd('/');
            if (folder != "Assets" && !folder.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) return UcliToolResult.Fail("Folder path must be under Assets/.");
            if (dimension != PhysicsParams.Dim3D && dimension != PhysicsParams.Dim2D) return UcliToolResult.Fail(PhysicsParams.InvalidDimension(dimension));

            AssetPaths.EnsureFolder(folder);
            return dimension == PhysicsParams.Dim2D ? Create2D(name, folder, p) : Create3D(name, folder, p);
        }

        /// <summary>`path`, `dimension`, `properties` ({name: value}) -> those values set on the material asset.</summary>
        public static UcliToolResult Configure(JObject p)
        {
            var dimension = PhysicsParams.Dimension(p);
            var raw = ParamReader.TextOf(p, "path");
            if (string.IsNullOrEmpty(raw)) return UcliToolResult.Fail("'path' parameter is required.");
            if (!AssetPaths.TryNormalize(raw, out var path)) return UcliToolResult.Fail("Invalid asset path.");
            var properties = ParamReader.Structured(p, "properties") as JObject;
            if (properties == null || properties.Count == 0) return UcliToolResult.Fail("'properties' parameter is required and must be a non-empty object.");
            if (dimension != PhysicsParams.Dim3D && dimension != PhysicsParams.Dim2D) return UcliToolResult.Fail(PhysicsParams.InvalidDimension(dimension));
            return dimension == PhysicsParams.Dim2D ? Configure2D(path, properties) : Configure3D(path, properties);
        }

        /// <summary>`target`, `search_method`, `material_path`, `collider_type`, `component_index` -> the material set on that collider.</summary>
        public static UcliToolResult Assign(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            if (string.IsNullOrEmpty(target)) return UcliToolResult.Fail("'target' parameter is required.");
            var raw = ParamReader.TextOf(p, "material_path");
            if (string.IsNullOrEmpty(raw)) return UcliToolResult.Fail("'material_path' parameter is required.");
            if (!AssetPaths.TryNormalize(raw, out var materialPath)) return UcliToolResult.Fail("Invalid material path.");

            var colliderType = ParamReader.TextOf(p, "collider_type");
            var index = ParamReader.IntOf(p, "component_index");
            var go = PhysicsParams.FindTarget(p);
            if (go == null) return UcliToolResult.Fail($"GameObject not found: '{target}'.");

            var material3D = AssetDatabase.LoadAssetAtPath<Material3D>(materialPath);
            var material2D = AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>(materialPath);
            if (material3D == null && material2D == null) return UcliToolResult.Fail($"No physics material found at path: '{materialPath}'.");

            if (material3D != null)
            {
                var collider = FindCollider<Collider>(go, colliderType, index);
                if (collider != null)
                {
                    Undo.RecordObject(collider, "Assign Physics Material");
                    collider.sharedMaterial = material3D;
                    EditorUtility.SetDirty(collider);
                    return Assigned("3D", go, collider, materialPath);
                }
                var outOfRange = OutOfRange<Collider>(go, colliderType, index, "3D");
                if (outOfRange != null) return outOfRange;
            }
            if (material2D != null)
            {
                var collider = FindCollider<Collider2D>(go, colliderType, index);
                if (collider != null)
                {
                    Undo.RecordObject(collider, "Assign Physics Material 2D");
                    collider.sharedMaterial = material2D;
                    EditorUtility.SetDirty(collider);
                    return Assigned("2D", go, collider, materialPath);
                }
                var outOfRange = OutOfRange<Collider2D>(go, colliderType, index, "2D");
                if (outOfRange != null) return outOfRange;
            }
            return UcliToolResult.Fail($"No suitable collider found on '{go.name}'.");
        }

        private static UcliToolResult Create3D(string name, string folder, JObject p)
        {
            var dynamicFriction = PhysicsParams.Float(p, "dynamic_friction") ?? 0.6f;
            var staticFriction = PhysicsParams.Float(p, "static_friction") ?? 0.6f;
            var bounciness = PhysicsParams.Float(p, "bounciness") ?? 0f;
            var assetPath = $"{folder}/{name}{Extension3D}";
            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath) != null)
            {
                return UcliToolResult.Fail($"A physics material already exists at '{assetPath}'. Use configure_physics_material to modify it.");
            }

            var material = new Material3D(name) { dynamicFriction = dynamicFriction, staticFriction = staticFriction, bounciness = bounciness };
            if (Enum.TryParse<Combine3D>(ParamReader.TextOf(p, "friction_combine") ?? "", true, out var friction)) material.frictionCombine = friction;
            if (Enum.TryParse<Combine3D>(ParamReader.TextOf(p, "bounce_combine") ?? "", true, out var bounce)) material.bounceCombine = bounce;

            AssetDatabase.CreateAsset(material, assetPath);
            AssetDatabase.SaveAssetIfDirty(material);
            return UcliToolResult.Ok(new JObject
            {
                ["path"] = assetPath,
                ["dimension"] = PhysicsParams.Dim3D,
                ["dynamicFriction"] = dynamicFriction,
                ["staticFriction"] = staticFriction,
                ["bounciness"] = bounciness,
                ["frictionCombine"] = material.frictionCombine.ToString(),
                ["bounceCombine"] = material.bounceCombine.ToString(),
            }, $"Created 3D physics material '{name}' at '{assetPath}'.");
        }

        private static UcliToolResult Create2D(string name, string folder, JObject p)
        {
            var friction = PhysicsParams.Float(p, "friction") ?? 0.4f;
            var bounciness = PhysicsParams.Float(p, "bounciness") ?? 0f;
            var assetPath = $"{folder}/{name}{Extension2D}";
            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath) != null)
            {
                return UcliToolResult.Fail($"A 2D physics material already exists at '{assetPath}'. Use configure_physics_material to modify it.");
            }

            var created2D = new PhysicsMaterial2D(name) { friction = friction, bounciness = bounciness };
            AssetDatabase.CreateAsset(created2D, assetPath);
            AssetDatabase.SaveAssetIfDirty(created2D);
            return UcliToolResult.Ok(
                new JObject { ["path"] = assetPath, ["dimension"] = PhysicsParams.Dim2D, ["friction"] = friction, ["bounciness"] = bounciness },
                $"Created 2D physics material '{name}' at '{assetPath}'.");
        }

        private static UcliToolResult Configure3D(string path, JObject properties)
        {
            var unknown = Unknown(properties, Keys3D);
            if (unknown.Count > 0) return UcliToolResult.Fail($"Unknown 3D physics material property(ies): {string.Join(", ", unknown)}.");
            var material = AssetDatabase.LoadAssetAtPath<Material3D>(path);
            if (material == null) return UcliToolResult.Fail($"No 3D physics material found at: '{path}'.");

            Undo.RecordObject(material, "Configure Physics Material");
            var changed = new JArray();
            foreach (var property in properties.Properties())
            {
                switch (Normalize(property.Name))
                {
                    case "dynamicfriction":
                        material.dynamicFriction = property.Value.Value<float>();
                        changed.Add("dynamicFriction");
                        break;
                    case "staticfriction":
                        material.staticFriction = property.Value.Value<float>();
                        changed.Add("staticFriction");
                        break;
                    case "bounciness":
                        material.bounciness = property.Value.Value<float>();
                        changed.Add("bounciness");
                        break;
                    case "frictioncombine":
                        if (!Enum.TryParse<Combine3D>(property.Value.ToString(), true, out var friction))
                        {
                            return UcliToolResult.Fail($"Invalid friction_combine value: '{property.Value}'. Valid values: {CombineValues}.");
                        }
                        material.frictionCombine = friction;
                        changed.Add("frictionCombine");
                        break;
                    case "bouncecombine":
                        if (!Enum.TryParse<Combine3D>(property.Value.ToString(), true, out var bounce))
                        {
                            return UcliToolResult.Fail($"Invalid bounce_combine value: '{property.Value}'. Valid values: {CombineValues}.");
                        }
                        material.bounceCombine = bounce;
                        changed.Add("bounceCombine");
                        break;
                }
            }
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            return UcliToolResult.Ok(new JObject { ["path"] = path, ["changed"] = changed },
                $"Updated {changed.Count} property(ies) on 3D physics material at '{path}'.");
        }

        private static UcliToolResult Configure2D(string path, JObject properties)
        {
            var unknown = Unknown(properties, Keys2D);
            if (unknown.Count > 0) return UcliToolResult.Fail($"Unknown 2D physics material property(ies): {string.Join(", ", unknown)}.");
            var material = AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>(path);
            if (material == null) return UcliToolResult.Fail($"No 2D physics material found at: '{path}'.");

            Undo.RecordObject(material, "Configure Physics Material 2D");
            var changed = new JArray();
            foreach (var property in properties.Properties())
            {
                switch (Normalize(property.Name))
                {
                    case "friction":
                        material.friction = property.Value.Value<float>();
                        changed.Add("friction");
                        break;
                    case "bounciness":
                        material.bounciness = property.Value.Value<float>();
                        changed.Add("bounciness");
                        break;
                }
            }
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            return UcliToolResult.Ok(new JObject { ["path"] = path, ["changed"] = changed },
                $"Updated {changed.Count} property(ies) on 2D physics material at '{path}'.");
        }

        private static UcliToolResult Assigned(string dimension, GameObject go, Component collider, string materialPath) =>
            UcliToolResult.Ok(
                new JObject { ["gameObject"] = go.name, ["collider"] = collider.GetType().Name, ["materialPath"] = materialPath },
                $"Assigned {dimension} physics material to {collider.GetType().Name} on '{go.name}'.");

        private static string Normalize(string name) => name.ToLowerInvariant().Replace("_", "");

        private static List<string> Unknown(JObject properties, string[] valid) =>
            properties.Properties().Select(property => property.Name).Where(name => Array.IndexOf(valid, Normalize(name)) < 0).ToList();

        /// <summary>The collider of the type (or any collider) at <paramref name="index"/> among those of that type; the first one when no index is given.</summary>
        private static T FindCollider<T>(GameObject go, string colliderType, int? index) where T : Component
        {
            var type = typeof(T);
            if (!string.IsNullOrEmpty(colliderType))
            {
                if (!ComponentTypes.TryResolve(colliderType, out type, out _) || !typeof(T).IsAssignableFrom(type)) return null;
            }
            var components = go.GetComponents(type);
            if (!index.HasValue) return components.Length > 0 ? components[0] as T : null;
            return index.Value >= 0 && index.Value < components.Length ? components[index.Value] as T : null;
        }

        /// <summary>The "no such collider" error when an index or type was asked for and nothing matched; null when none was asked.</summary>
        private static UcliToolResult OutOfRange<T>(GameObject go, string colliderType, int? index, string dimension) where T : Component
        {
            if (!index.HasValue) return null;
            var type = typeof(T);
            if (!string.IsNullOrEmpty(colliderType))
            {
                if (!ComponentTypes.TryResolve(colliderType, out type, out _) || !typeof(T).IsAssignableFrom(type))
                {
                    return UcliToolResult.Fail($"Unknown or invalid {dimension} collider type: '{colliderType}'.");
                }
            }
            return UcliToolResult.Fail($"component_index {index.Value} out of range. Found {go.GetComponents(type).Length} '{type.Name}' collider(s) on '{go.name}'.");
        }
    }
}
