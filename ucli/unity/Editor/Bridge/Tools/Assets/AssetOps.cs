using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `asset search|info|create|modify|move|duplicate|delete|folder|import`. Every answer that describes an asset carries
    /// <see cref="AssetData.Describe"/>. Nothing here saves assets other than the one it changed: a global SaveAssets would
    /// write whatever else the user left unsaved.
    /// </summary>
    internal static class AssetOps
    {
        public const int DefaultSearchPage = 50;

        // ---- reads ----

        /// <summary>`searchPattern`, `filterType`, `path` (a folder), `pageNumber`, `pageSize` -> `{totalAssets, pageSize, pageNumber, assets}`.</summary>
        public static UcliToolResult Search(JObject p)
        {
            var filters = new List<string>();
            var pattern = ParamReader.TextOf(p, "searchPattern");
            var type = ParamReader.TextOf(p, "filterType");
            if (!string.IsNullOrEmpty(pattern)) filters.Add(pattern);
            if (!string.IsNullOrEmpty(type)) filters.Add("t:" + type);

            string[] scope = null;
            var folder = ParamReader.TextOf(p, "path");
            if (!string.IsNullOrEmpty(folder))
            {
                if (!AssetPaths.TryNormalize(folder, out var normalised)) return InvalidPath(folder);
                if (!AssetDatabase.IsValidFolder(normalised)) return UcliToolResult.Fail($"Search path '{normalised}' is not a folder.");
                scope = new[] { normalised };
            }

            var size = ParamReader.IntOf(p, "pageSize") ?? DefaultSearchPage;
            if (size < 1) size = DefaultSearchPage;
            var number = Math.Max(1, ParamReader.IntOf(p, "pageNumber") ?? 1);
            var paths = AssetDatabase.FindAssets(string.Join(" ", filters), scope)
                .Select(AssetDatabase.GUIDToAssetPath).Where(path => !string.IsNullOrEmpty(path)).ToList();
            var page = new JArray(paths.Skip((number - 1) * size).Take(size).Select(path => (JToken)AssetData.Describe(path)));
            return UcliToolResult.Ok(new JObject
            {
                ["totalAssets"] = paths.Count,
                ["pageSize"] = size,
                ["pageNumber"] = number,
                ["assets"] = page,
            }, $"Found {paths.Count} asset(s). Returning page {number} ({page.Count} assets).");
        }

        /// <summary>`path`, `generatePreview` -> the asset's description.</summary>
        public static UcliToolResult Info(JObject p)
        {
            if (!TryExisting(p, "path", "get_info", out var path, out var failure)) return failure;
            return UcliToolResult.Ok(AssetData.Describe(path, ParamReader.FlagOf(p, "generatePreview") ?? false), "Asset info retrieved.");
        }

        // ---- changes ----

        /// <summary>`path`, `assetType` (Folder, Material, PhysicsMaterial, or a ScriptableObject class), `properties` -> the new asset.</summary>
        public static UcliToolResult Create(JObject p)
        {
            var raw = ParamReader.TextOf(p, "path");
            var assetType = ParamReader.TextOf(p, "assetType");
            if (string.IsNullOrEmpty(raw)) return UcliToolResult.Fail("'path' is required for create.");
            if (string.IsNullOrEmpty(assetType)) return UcliToolResult.Fail("'assetType' is required for create.");
            if (!AssetPaths.TryNormalize(raw, out var path)) return InvalidPath(raw);
            var properties = p["properties"] as JObject;

            if (assetType.Equals("folder", StringComparison.OrdinalIgnoreCase)) return Folder(new JObject { ["path"] = path });
            var maker = MakerFor(assetType, properties, out var extension, out var failure);
            if (maker == null) return failure;

            if (string.IsNullOrEmpty(Path.GetExtension(path))) path += extension;
            if (AssetData.Exists(path)) return UcliToolResult.Fail($"Asset already exists at path: {path}");
            AssetPaths.EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));

            UnityEngine.Object created;
            try
            {
                created = maker();
                AssetDatabase.CreateAsset(created, path);
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to create asset at '{path}': {ex.Message}");
            }
            if (properties != null && properties.HasValues && !(created is Material))
            {
                var errors = PropertyWriter.Apply(created, properties);
                if (errors.Count > 0) return UcliToolResult.Fail($"Asset created at '{path}' but not all properties applied: {string.Join("; ", errors)}");
            }
            EditorUtility.SetDirty(created);
            AssetDatabase.SaveAssetIfDirty(created);
            return UcliToolResult.Ok(AssetData.Describe(path), $"Asset '{path}' created successfully.");
        }

        /// <summary>`path`, `properties` -> the asset with those properties set (a prefab: `{Component: {field: value}}`).</summary>
        public static UcliToolResult Modify(JObject p)
        {
            if (!TryExisting(p, "path", "modify", out var path, out var failure)) return failure;
            if (!(p["properties"] is JObject properties) || !properties.HasValues) return UcliToolResult.Fail("'properties' are required for modify.");
            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            if (asset == null) return UcliToolResult.Fail($"Failed to load asset at path: {path}");

            var errors = new List<string>();
            var applied = 0;
            try
            {
                applied = ApplyTo(asset, path, properties, errors);
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to modify asset '{path}': {ex.Message}");
            }
            if (applied == 0 && errors.Count > 0) return UcliToolResult.Fail($"Nothing was changed on '{path}': {string.Join("; ", errors)}");
            if (applied == 0) return UcliToolResult.Ok(AssetData.Describe(path), $"No applicable or modifiable properties found for asset '{path}'. Check component names, property names, and values.");

            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            var note = errors.Count == 0 ? "" : $" Skipped: {string.Join("; ", errors)}";
            return UcliToolResult.Ok(AssetData.Describe(path), $"Asset '{path}' modified successfully.{note}");
        }

        /// <summary>`path` (a folder to make, its parents too) -> the folder. One that exists already is answered, not an error.</summary>
        public static UcliToolResult Folder(JObject p)
        {
            var raw = ParamReader.TextOf(p, "path");
            if (string.IsNullOrEmpty(raw)) return UcliToolResult.Fail("'path' is required for create_folder.");
            if (!AssetPaths.TryNormalize(raw, out var path)) return InvalidPath(raw);
            if (AssetDatabase.IsValidFolder(path)) return UcliToolResult.Ok(AssetData.Describe(path), $"Folder already exists at path: {path}");
            if (AssetData.Exists(path)) return UcliToolResult.Fail($"An asset (not a folder) already exists at path: {path}");
            try
            {
                AssetPaths.EnsureFolder(path);
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to create folder '{path}': {ex.Message}");
            }
            if (!AssetDatabase.IsValidFolder(path)) return UcliToolResult.Fail($"Failed to create folder '{path}'. Check logs and permissions.");
            return UcliToolResult.Ok(AssetData.Describe(path), $"Folder '{path}' created successfully.");
        }

        /// <summary>`path` -> imports it again, settings and all.</summary>
        public static UcliToolResult Import(JObject p)
        {
            if (!TryExisting(p, "path", "reimport", out var path, out var failure)) return failure;
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return UcliToolResult.Ok(AssetData.Describe(path), $"Asset '{path}' reimported.");
        }

        /// <summary>`path` -> moved to the OS trash (so it can be got back); the project root folders are refused.</summary>
        public static UcliToolResult Delete(JObject p)
        {
            if (AssetPaths.TryNormalize(ParamReader.TextOf(p, "path") ?? "", out var rootCheck) && IsRoot(rootCheck)) return UcliToolResult.Fail($"Refusing to delete '{rootCheck}': it is a root folder of the project.");
            if (!TryExisting(p, "path", "delete", out var path, out var failure)) return failure;
            try
            {
                if (!AssetDatabase.MoveAssetToTrash(path)) return UcliToolResult.Fail($"Failed to delete asset '{path}'. Check logs or if the file is locked.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Error deleting asset '{path}': {ex.Message}");
            }
            return UcliToolResult.Ok(null, $"Asset '{path}' deleted successfully.");
        }

        /// <summary>`path`, `destination` (omitted: a free name beside the source) -> the copy.</summary>
        public static UcliToolResult Duplicate(JObject p)
        {
            var raw = ParamReader.TextOf(p, "path");
            if (string.IsNullOrEmpty(raw)) return UcliToolResult.Fail("'path' is required for duplicate.");
            if (!AssetPaths.TryNormalize(raw, out var source)) return InvalidPath(raw);
            if (!AssetData.Exists(source)) return UcliToolResult.Fail($"Source asset not found at path: {source}");

            string destination;
            var requested = ParamReader.TextOf(p, "destination");
            if (string.IsNullOrEmpty(requested))
            {
                destination = AssetDatabase.GenerateUniqueAssetPath(source);
            }
            else
            {
                if (!AssetPaths.TryNormalize(requested, out destination)) return InvalidPath(requested);
                if (AssetData.Exists(destination)) return UcliToolResult.Fail($"Asset already exists at destination path: {destination}");
                AssetPaths.EnsureFolder(Path.GetDirectoryName(destination).Replace('\\', '/'));
            }
            try
            {
                if (!AssetDatabase.CopyAsset(source, destination)) return UcliToolResult.Fail($"Failed to duplicate asset from '{source}' to '{destination}'.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Error duplicating asset '{source}': {ex.Message}");
            }
            return UcliToolResult.Ok(AssetData.Describe(destination), $"Asset '{source}' duplicated to '{destination}'.");
        }

        /// <summary>`path`, `destination` -> the asset at its new path (a rename when only the name differs). Its GUID, so its references, stay.</summary>
        public static UcliToolResult Move(JObject p)
        {
            var raw = ParamReader.TextOf(p, "path");
            var target = ParamReader.TextOf(p, "destination");
            if (string.IsNullOrEmpty(raw)) return UcliToolResult.Fail("'path' is required for move/rename.");
            if (string.IsNullOrEmpty(target)) return UcliToolResult.Fail("'destination' path is required for move/rename.");
            if (!AssetPaths.TryNormalize(raw, out var source)) return InvalidPath(raw);
            if (!AssetPaths.TryNormalize(target, out var destination)) return InvalidPath(target);
            if (IsRoot(source)) return UcliToolResult.Fail($"Refusing to move '{source}': it is a root folder of the project.");
            if (!AssetData.Exists(source)) return UcliToolResult.Fail($"Source asset not found at path: {source}");
            if (AssetData.Exists(destination)) return UcliToolResult.Fail($"An asset already exists at the destination path: {destination}");

            AssetPaths.EnsureFolder(Path.GetDirectoryName(destination).Replace('\\', '/'));
            var refusal = AssetDatabase.ValidateMoveAsset(source, destination);
            if (!string.IsNullOrEmpty(refusal)) return UcliToolResult.Fail($"Failed to move/rename asset from '{source}' to '{destination}': {refusal}");
            // MoveAsset answers an error message, and the empty string when it worked.
            var error = AssetDatabase.MoveAsset(source, destination);
            if (!string.IsNullOrEmpty(error)) return UcliToolResult.Fail($"Failed to move/rename asset from '{source}' to '{destination}': {error}");
            return UcliToolResult.Ok(AssetData.Describe(destination), $"Asset moved/renamed from '{source}' to '{destination}'.");
        }

        // ---- helpers ----

        private static UcliToolResult InvalidPath(string raw) =>
            UcliToolResult.Fail(AssetPaths.Refusal(raw, $"Invalid asset path '{raw}'. Path traversal sequences are not allowed."));

        private static bool IsRoot(string path) =>
            path.Equals("Assets", StringComparison.OrdinalIgnoreCase) || path.Equals("Packages", StringComparison.OrdinalIgnoreCase);

        /// <summary>The normalised path in <paramref name="key"/>, which must name an asset that exists.</summary>
        private static bool TryExisting(JObject p, string key, string action, out string path, out UcliToolResult failure)
        {
            path = null;
            failure = null;
            var raw = ParamReader.TextOf(p, key);
            if (string.IsNullOrEmpty(raw))
            {
                failure = UcliToolResult.Fail($"'{key}' is required for {action}.");
                return false;
            }
            if (!AssetPaths.TryNormalize(raw, out path))
            {
                failure = InvalidPath(raw);
                return false;
            }
            if (AssetData.Exists(path)) return true;
            failure = UcliToolResult.Fail($"Asset not found at path: {path}");
            return false;
        }

        /// <summary>The factory of the new asset's object and the extension its file gets when the path has none; null with a failure when the type is not supported.</summary>
        private static Func<UnityEngine.Object> MakerFor(string assetType, JObject properties, out string extension, out UcliToolResult failure)
        {
            failure = null;
            switch (assetType.ToLowerInvariant())
            {
                case "material":
                    var requested = properties?["shader"]?.ToString();
                    var shader = MaterialShaders.Resolve(requested);
                    if (shader == null)
                    {
                        extension = null;
                        failure = UcliToolResult.Fail($"Could not find a project-compatible shader (requested: '{requested ?? "none"}'). Consider installing URP/HDRP or provide an explicit shader name or path.");
                        return null;
                    }
                    extension = ".mat";
                    return () => NewMaterial(shader, properties);
                case "physicsmaterial":
                case "physicmaterial":
                    extension = ".physicMaterial";
                    return () => NewPhysicsMaterial();
            }
            var type = FindScriptableObjectType(assetType);
            if (type != null)
            {
                extension = ".asset";
                return () => ScriptableObject.CreateInstance(type);
            }
            extension = null;
            failure = UcliToolResult.Fail($"Creation for asset type '{assetType}' is not supported. Supported: Folder, Material, PhysicsMaterial, or the name of a ScriptableObject class.");
            return null;
        }

        private static Material NewMaterial(Shader shader, JObject properties)
        {
            var material = new Material(shader);
            if (properties == null) return material;
            var errors = MaterialShaders.Apply(material, properties, out _);
            if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors));
            return material;
        }

        private static UnityEngine.Object NewPhysicsMaterial()
        {
#if UNITY_6000_0_OR_NEWER
            return new PhysicsMaterial();
#else
            return new PhysicMaterial();
#endif
        }

        private static Type FindScriptableObjectType(string name)
        {
            var matches = TypeCache.GetTypesDerivedFrom<ScriptableObject>()
                .Where(t => !t.IsAbstract && !t.IsGenericTypeDefinition && (t.FullName == name || t.Name == name))
                .OrderBy(t => t.FullName == name ? 0 : 1)
                .ToList();
            return matches.Count > 0 ? matches[0] : null;
        }

        /// <summary>Sets the properties on the asset (components of a prefab, a material's shader properties, an importer's settings, or members of the object); returns how many were applied.</summary>
        private static int ApplyTo(UnityEngine.Object asset, string path, JObject properties, List<string> errors)
        {
            switch (asset)
            {
                case GameObject prefab:
                    return ApplyToComponents(prefab, properties, errors);
                case Material material:
                    errors.AddRange(MaterialShaders.Apply(material, properties, out var applied));
                    return applied;
                case Texture _:
                    return ApplyToImporter(path, properties, errors);
                default:
                    return ApplyToMembers(asset, properties, errors);
            }
        }

        private static int ApplyToComponents(GameObject prefab, JObject properties, List<string> errors)
        {
            var applied = 0;
            foreach (var entry in properties.Properties())
            {
                if (!(entry.Value is JObject values) || !values.HasValues)
                {
                    errors.Add($"'{entry.Name}': a prefab takes {{\"Component\": {{\"field\": value}}}}");
                    continue;
                }
                if (!ComponentTypes.TryResolve(entry.Name, out var type, out var problem))
                {
                    errors.Add(problem);
                    continue;
                }
                var component = prefab.GetComponent(type);
                if (component == null)
                {
                    errors.Add($"Component '{entry.Name}' not found on '{prefab.name}'.");
                    continue;
                }
                var failures = PropertyWriter.Apply(component, values);
                applied += values.Count - failures.Count;
                errors.AddRange(failures);
            }
            return applied;
        }

        private static int ApplyToImporter(string path, JObject properties, List<string> errors)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                errors.Add($"No texture importer for {path}.");
                return 0;
            }
            var failures = PropertyWriter.Apply(importer, properties);
            errors.AddRange(failures);
            var applied = properties.Count - failures.Count;
            if (applied > 0)
            {
                importer.SaveAndReimport();
            }
            return applied;
        }

        private static int ApplyToMembers(UnityEngine.Object asset, JObject properties, List<string> errors)
        {
            var failures = PropertyWriter.Apply(asset, properties);
            errors.AddRange(failures);
            return properties.Count - failures.Count;
        }
    }
}
