using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`shader create|read|update|delete`: a `.shader` text asset named `name` in a folder under Assets/ (default `Assets/Shaders`).</summary>
    internal static class ShaderOps
    {
        public const string DefaultFolderPath = "Assets/Shaders";
        public const int EncodeAbove = 10000;
        private static readonly Regex ValidName = new Regex("^[a-zA-Z_][a-zA-Z0-9_]*$");

        /// <summary>`name`, `path` (folder), `contents` (or `encodedContents` + `contentsEncoded`) -> `{path}` of the new file.</summary>
        public static UcliToolResult Create(JObject p)
        {
            if (!TryResolve(p, out var location, out var failure)) return failure;
            if (!TryContents(p, out var contents, out failure)) return failure;
            if (File.Exists(location.DiskPath)) return UcliToolResult.Fail($"Shader already exists at '{location.AssetPath}'. Use 'update' action to modify.");
            if (Shader.Find(location.Name) != null) return UcliToolResult.Fail($"A shader with name '{location.Name}' already exists in the project. Choose a different name.");
            try
            {
                AssetPaths.EnsureFolder(location.Folder);
                File.WriteAllText(location.DiskPath, string.IsNullOrEmpty(contents) ? ShaderTemplate.Unlit(location.Name) : contents, new UTF8Encoding(false));
                AssetDatabase.ImportAsset(location.AssetPath, ImportAssetOptions.ForceSynchronousImport);
                return UcliToolResult.Ok(new JObject { ["path"] = location.AssetPath }, $"Shader '{location.Name}.shader' created successfully at '{location.AssetPath}'.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to create shader '{location.AssetPath}': {ex.Message}");
            }
        }

        /// <summary>`name`, `path` -> `{path, contents, encodedContents, contentsEncoded}`; the base64 copy only for a large file.</summary>
        public static UcliToolResult Read(JObject p)
        {
            if (!TryResolve(p, out var location, out var failure)) return failure;
            if (!File.Exists(location.DiskPath)) return UcliToolResult.Fail($"Shader not found at '{location.AssetPath}'.");
            try
            {
                var contents = File.ReadAllText(location.DiskPath);
                var large = contents.Length > EncodeAbove;
                return UcliToolResult.Ok(new JObject
                {
                    ["path"] = location.AssetPath,
                    ["contents"] = contents,
                    ["encodedContents"] = large ? new JValue(Convert.ToBase64String(Encoding.UTF8.GetBytes(contents))) : JValue.CreateNull(),
                    ["contentsEncoded"] = large,
                }, $"Shader '{Path.GetFileName(location.AssetPath)}' read successfully.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to read shader '{location.AssetPath}': {ex.Message}");
            }
        }

        /// <summary>`name`, `path`, `contents` -> the file overwritten; `{path}`.</summary>
        public static UcliToolResult Update(JObject p)
        {
            if (!TryResolve(p, out var location, out var failure)) return failure;
            if (!TryContents(p, out var contents, out failure)) return failure;
            if (!File.Exists(location.DiskPath)) return UcliToolResult.Fail($"Shader not found at '{location.AssetPath}'. Use 'create' action to add a new shader.");
            if (string.IsNullOrEmpty(contents)) return UcliToolResult.Fail("Content is required for the 'update' action.");
            try
            {
                File.WriteAllText(location.DiskPath, contents, new UTF8Encoding(false));
                AssetDatabase.ImportAsset(location.AssetPath, ImportAssetOptions.ForceSynchronousImport);
                return UcliToolResult.Ok(new JObject { ["path"] = location.AssetPath }, $"Shader '{Path.GetFileName(location.AssetPath)}' updated successfully.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to update shader '{location.AssetPath}': {ex.Message}");
            }
        }

        /// <summary>`name`, `path` -> the file deleted through the AssetDatabase.</summary>
        public static UcliToolResult Delete(JObject p)
        {
            if (!TryResolve(p, out var location, out var failure)) return failure;
            if (!File.Exists(location.DiskPath)) return UcliToolResult.Fail($"Shader not found at '{location.AssetPath}'.");
            try
            {
                if (!AssetDatabase.DeleteAsset(location.AssetPath)) return UcliToolResult.Fail($"Failed to delete shader through Unity's AssetDatabase: '{location.AssetPath}'");
                return UcliToolResult.Ok(null, $"Shader '{Path.GetFileName(location.AssetPath)}' deleted successfully.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to delete shader '{location.AssetPath}': {ex.Message}");
            }
        }

        private static bool TryResolve(JObject p, out ShaderLocation location, out UcliToolResult failure)
        {
            location = null;
            failure = null;
            var name = ParamReader.TextOf(p, "name");
            if (string.IsNullOrEmpty(name))
            {
                failure = UcliToolResult.Fail("Name parameter is required.");
                return false;
            }
            if (!ValidName.IsMatch(name))
            {
                failure = UcliToolResult.Fail($"Invalid shader name: '{name}'. Use only letters, numbers, underscores, and don't start with a number.");
                return false;
            }
            var folder = ParamReader.TextOf(p, "path");
            if (string.IsNullOrWhiteSpace(folder) || folder.Replace('\\', '/').Trim('/').Length == 0) folder = DefaultFolderPath;
            if (!AssetPaths.TryNormalize(folder, out var normalised))
            {
                failure = UcliToolResult.Fail(AssetPaths.Refusal(folder, $"Invalid path '{folder}': contains traversal sequences."));
                return false;
            }
            location = new ShaderLocation(name, normalised.Equals("Assets", StringComparison.OrdinalIgnoreCase) ? DefaultFolderPath : normalised.TrimEnd('/'));
            return true;
        }

        private static bool TryContents(JObject p, out string contents, out UcliToolResult failure)
        {
            failure = null;
            contents = ParamReader.TextOf(p, "contents");
            if (ParamReader.FlagOf(p, "contentsEncoded") != true) return true;
            var encoded = ParamReader.TextOf(p, "encodedContents");
            if (encoded == null) return true;
            try
            {
                contents = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
                return true;
            }
            catch (FormatException ex)
            {
                failure = UcliToolResult.Fail($"Failed to decode shader contents: {ex.Message}");
                return false;
            }
        }
    }
}
