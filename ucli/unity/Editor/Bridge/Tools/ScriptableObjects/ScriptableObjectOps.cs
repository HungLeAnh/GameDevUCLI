using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `so create|modify`. Errors carry a code (`invalid_params`, `type_not_found`, `invalid_folder_path`, `target_not_found`,
    /// `asset_create_failed`, `compiling_or_reloading`) as the error text and the detail as data.
    /// </summary>
    internal static class ScriptableObjectOps
    {
        public const string CodeCompiling = "compiling_or_reloading";
        public const string CodeInvalidParams = "invalid_params";
        public const string CodeTypeNotFound = "type_not_found";
        public const string CodeInvalidFolder = "invalid_folder_path";
        public const string CodeTargetNotFound = "target_not_found";
        public const string CodeCreateFailed = "asset_create_failed";
        private static readonly Regex DriveOrScheme = new Regex(@"^[a-zA-Z]:");

        /// <summary>`typeName`, `folderPath`, `assetName`, `overwrite`, `patches` -> `{guid, path, typeNameResolved, patchResults, warnings}`.</summary>
        public static UcliToolResult Create(JObject p)
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return Error(CodeCompiling, new JObject { ["hint"] = "retry" });
            var typeName = ParamReader.TextOf(p, "typeName");
            var folderPath = ParamReader.TextOf(p, "folderPath");
            var assetName = ParamReader.TextOf(p, "assetName");
            var overwrite = ParamReader.FlagOf(p, "overwrite") ?? false;
            if (string.IsNullOrWhiteSpace(typeName)) return Invalid("'typeName' is required.");
            if (string.IsNullOrWhiteSpace(folderPath)) return Invalid("'folderPath' is required.");
            if (string.IsNullOrWhiteSpace(assetName)) return Invalid("'assetName' is required.");
            if (assetName.Contains("/") || assetName.Contains("\\")) return Invalid("'assetName' must not contain path separators.");
            if (!TryFolder(folderPath, out var folder, out var folderError)) return Error(CodeInvalidFolder, new JObject { ["message"] = folderError, ["folderPath"] = folderPath });
            if (!ScriptableObjectTypes.TryResolve(typeName, out var type, out var typeError)) return Error(CodeTypeNotFound, new JObject { ["message"] = typeError, ["typeName"] = typeName });

            AssetPaths.EnsureFolder(folder);
            var desired = $"{folder}/{(assetName.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) ? assetName : assetName + ".asset")}";
            var path = overwrite ? desired : AssetDatabase.GenerateUniqueAssetPath(desired);
            ScriptableObject instance;
            try
            {
                instance = ScriptableObject.CreateInstance(type);
                if (instance == null) return Error(CodeCreateFailed, new JObject { ["message"] = "CreateInstance returned null.", ["typeName"] = type.FullName });
                instance = Place(instance, path, overwrite);
            }
            catch (Exception ex)
            {
                return Error(CodeCreateFailed, new JObject { ["message"] = ex.Message, ["path"] = path });
            }

            JToken patchResults = JValue.CreateNull();
            if (ParamReader.Structured(p, "patches") is JArray patches && patches.Count > 0) patchResults = SerializedPatcher.Apply(instance, patches);
            EditorUtility.SetDirty(instance);
            AssetDatabase.SaveAssetIfDirty(instance);
            return UcliToolResult.Ok(new JObject
            {
                ["guid"] = AssetDatabase.AssetPathToGUID(path),
                ["path"] = path,
                ["typeNameResolved"] = type.FullName,
                ["patchResults"] = patchResults,
                ["warnings"] = JValue.CreateNull(),
            }, "ScriptableObject created.");
        }

        /// <summary>`target` (`{guid|path}`, a JSON string of it, or an asset path), `patches`, `dryRun` -> `{targetGuid, targetPath, targetTypeName, results, warnings}`.</summary>
        public static UcliToolResult Modify(JObject p)
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return Error(CodeCompiling, new JObject { ["hint"] = "retry" });
            if (!TryTarget(ParamReader.Structured(p, "target"), out var target, out var targetPath, out var targetGuid, out var failure)) return failure;
            var token = ParamReader.Structured(p, "patches");
            var where = new JObject { ["targetPath"] = targetPath, ["targetGuid"] = targetGuid };
            if (token == null) return Error(CodeInvalidParams, Merge(where, "'patches' is required."));
            if (!(token is JArray patches)) return Error(CodeInvalidParams, Merge(where, "'patches' must be an array."));

            if (ParamReader.FlagOf(p, "dryRun") ?? false)
            {
                var checks = SerializedPatcher.Validate(target, patches);
                return UcliToolResult.Ok(new JObject
                {
                    ["targetGuid"] = targetGuid,
                    ["targetPath"] = targetPath,
                    ["targetTypeName"] = target.GetType().FullName,
                    ["dryRun"] = true,
                    ["valid"] = checks.All(check => (bool)check["ok"]),
                    ["validationResults"] = checks,
                }, "Dry-run validation complete.");
            }
            return UcliToolResult.Ok(new JObject
            {
                ["targetGuid"] = targetGuid,
                ["targetPath"] = targetPath,
                ["targetTypeName"] = target.GetType().FullName,
                ["results"] = SerializedPatcher.Apply(target, patches),
                ["warnings"] = JValue.CreateNull(),
            }, "Serialized properties patched.");
        }

        /// <summary>The new asset at the path; with <paramref name="overwrite"/> an existing asset of the same type is rewritten in place so its GUID stays.</summary>
        private static ScriptableObject Place(ScriptableObject instance, string path, bool overwrite)
        {
            if (overwrite)
            {
                var existing = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
                if (existing != null && existing.GetType() == instance.GetType())
                {
                    EditorUtility.CopySerialized(instance, existing);
                    existing.name = Path.GetFileNameWithoutExtension(path);
                    UnityEngine.Object.DestroyImmediate(instance);
                    EditorUtility.SetDirty(existing);
                    return existing;
                }
                if (existing != null) AssetDatabase.DeleteAsset(path);
            }
            instance.name = Path.GetFileNameWithoutExtension(path);
            AssetDatabase.CreateAsset(instance, path);
            return instance;
        }

        private static bool TryTarget(JToken token, out UnityEngine.Object target, out string path, out string guid, out UcliToolResult failure)
        {
            target = null;
            path = null;
            guid = null;
            failure = null;
            var reference = token is JObject map ? map : token != null && token.Type == JTokenType.String ? new JObject { ["path"] = token.ToString() } : null;
            if (reference == null)
            {
                failure = Invalid("'target' must be an object with {guid|path}.");
                return false;
            }
            guid = reference["guid"]?.ToString();
            var given = reference["path"]?.ToString();
            if (string.IsNullOrWhiteSpace(guid) && string.IsNullOrWhiteSpace(given))
            {
                failure = Invalid("'target' must include 'guid' or 'path'.");
                return false;
            }
            path = !string.IsNullOrWhiteSpace(guid) ? AssetDatabase.GUIDToAssetPath(guid) : (AssetPaths.TryNormalize(given, out var normalised) ? normalised : null);
            if (string.IsNullOrWhiteSpace(path))
            {
                failure = Error(CodeTargetNotFound, new JObject { ["message"] = "Could not resolve target path.", ["guid"] = guid, ["path"] = given });
                return false;
            }
            target = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            if (target == null)
            {
                failure = Error(CodeTargetNotFound, new JObject { ["message"] = "Target asset not found.", ["targetPath"] = path, ["targetGuid"] = guid });
                return false;
            }
            if (string.IsNullOrWhiteSpace(guid)) guid = AssetDatabase.AssetPathToGUID(path);
            return true;
        }

        private static bool TryFolder(string raw, out string folder, out string error)
        {
            folder = null;
            error = null;
            var text = Regex.Replace(raw.Trim().Replace('\\', '/'), "/{2,}", "/");
            if (text.StartsWith("/") || text.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || DriveOrScheme.IsMatch(text))
            {
                error = "Folder path must be a project-relative path under Assets/.";
                return false;
            }
            if (text.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase) || text.StartsWith("ProjectSettings/", StringComparison.OrdinalIgnoreCase) || text.StartsWith("Library/", StringComparison.OrdinalIgnoreCase))
            {
                error = "Folder path must be under Assets/.";
                return false;
            }
            if (text.Split('/').Contains(".."))
            {
                error = "Folder path must not contain '..'.";
                return false;
            }
            var rooted = text.Equals("Assets", StringComparison.OrdinalIgnoreCase) || text.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ? text : "Assets/" + text.TrimStart('/');
            folder = rooted.TrimEnd('/');
            return true;
        }

        private static JObject Merge(JObject where, string message)
        {
            var data = new JObject { ["message"] = message };
            foreach (var entry in where.Properties()) data[entry.Name] = entry.Value;
            return data;
        }

        private static UcliToolResult Invalid(string message) => Error(CodeInvalidParams, new JObject { ["message"] = message });

        private static UcliToolResult Error(string code, JObject data) => UcliToolResult.Fail(code, data);
    }
}
