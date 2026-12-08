using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `uitk create|read|update|delete|list|link-stylesheet`: UXML and USS files under Assets/ (written as UTF-8 without a
    /// BOM, which UI Builder needs) and the UI assets of the project.
    /// </summary>
    internal static class UiFileOps
    {
        public const string Uxml = ".uxml";
        public const string Uss = ".uss";
        public const int DefaultPageSize = 50;
        private static readonly UTF8Encoding NoBom = new UTF8Encoding(false);

        /// <summary>`path`, `contents` (or `encodedContents` + `contentsEncoded`) -> `{path}` of the new file; UXML is validated first.</summary>
        public static UcliToolResult Create(JObject p)
        {
            if (!TryPath(p, out var path, out var failure)) return failure;
            if (!TryContents(p, out var contents, out failure)) return failure;
            if (contents == null) return UcliToolResult.Fail("'contents' parameter is required for create.");
            var disk = ProjectFiles.DiskPath(path);
            if (File.Exists(disk)) return UcliToolResult.Fail($"File already exists at {path}. Use 'update' action to overwrite.");
            return Write(path, disk, contents, "Created");
        }

        /// <summary>`path` -> `{path, contents, encodedContents, contentsEncoded, lengthBytes}`.</summary>
        public static UcliToolResult Read(JObject p)
        {
            if (!TryPath(p, out var path, out var failure)) return failure;
            var disk = ProjectFiles.DiskPath(path);
            if (!File.Exists(disk)) return UcliToolResult.Fail($"File not found: {path}");
            var contents = File.ReadAllText(disk, Encoding.UTF8);
            var bytes = Encoding.UTF8.GetBytes(contents);
            return UcliToolResult.Ok(new JObject
            {
                ["path"] = path,
                ["contents"] = contents,
                ["encodedContents"] = Convert.ToBase64String(bytes),
                ["contentsEncoded"] = true,
                ["lengthBytes"] = bytes.Length,
            }, $"Read {Extension(path)} file at {path}");
        }

        /// <summary>`path`, `contents` -> the file overwritten; `{path}`.</summary>
        public static UcliToolResult Update(JObject p)
        {
            if (!TryPath(p, out var path, out var failure)) return failure;
            if (!TryContents(p, out var contents, out failure)) return failure;
            if (contents == null) return UcliToolResult.Fail("'contents' parameter is required for update.");
            var disk = ProjectFiles.DiskPath(path);
            if (!File.Exists(disk)) return UcliToolResult.Fail($"File not found: {path}. Use 'create' action for new files.");
            return Write(path, disk, contents, "Updated");
        }

        /// <summary>`path` -> the file deleted through the AssetDatabase; `{path}`.</summary>
        public static UcliToolResult Delete(JObject p)
        {
            if (!TryPath(p, out var path, out var failure)) return failure;
            if (!File.Exists(ProjectFiles.DiskPath(path))) return UcliToolResult.Fail($"File not found: {path}");
            try
            {
                if (!AssetDatabase.DeleteAsset(path)) return UcliToolResult.Fail($"Failed to delete file through AssetDatabase: '{path}'");
                return UcliToolResult.Ok(new JObject { ["path"] = path }, $"Deleted {Extension(path)} file at {path}");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to delete '{path}': {ex.Message}");
            }
        }

        /// <summary>`path` (folder), `filter_type` (uxml, uss, VisualTreeAsset, StyleSheet, PanelSettings), `page_size`, `page_number` -> `{total, pageSize, pageNumber, assets}`.</summary>
        public static UcliToolResult List(JObject p)
        {
            var scope = ParamReader.TextOf(p, "path") ?? "Assets";
            if (!AssetPaths.TryNormalize(scope, out var normalised)) return UcliToolResult.Fail(AssetPaths.Refusal(scope, "Invalid path: contains traversal sequences."));
            scope = normalised;
            var filter = ParamReader.TextOf(p, "filter_type");
            var size = ParamReader.IntOf(p, "page_size") ?? DefaultPageSize;
            var number = ParamReader.IntOf(p, "page_number") ?? 1;
            var folders = AssetDatabase.IsValidFolder(scope) ? new[] { scope } : null;

            var assets = new List<JToken>();
            if (Wants(filter, "uxml", "VisualTreeAsset")) assets.AddRange(Found("t:VisualTreeAsset", "uxml", folders));
            if (Wants(filter, "uss", "StyleSheet")) assets.AddRange(Found("t:StyleSheet", "uss", folders));
            if (Wants(filter, "PanelSettings")) assets.AddRange(Found("t:PanelSettings", "PanelSettings", folders));

            var page = assets.Skip((number - 1) * size).Take(size).ToList();
            return UcliToolResult.Ok(new JObject
            {
                ["total"] = assets.Count,
                ["pageSize"] = size,
                ["pageNumber"] = number,
                ["assets"] = new JArray(page),
            }, $"Found {assets.Count} UI asset(s). Returning page {number} ({page.Count} items).");
        }

        /// <summary>`path` (a .uxml), `stylesheet` (a .uss) -> a `Style` link added to the UXML's root; `{path, stylesheet}`.</summary>
        public static UcliToolResult LinkStylesheet(JObject p)
        {
            if (!TryPath(p, out var path, out var failure)) return failure;
            if (!path.EndsWith(Uxml, StringComparison.OrdinalIgnoreCase)) return UcliToolResult.Fail("'path' must point to a .uxml file.");
            var stylesheet = ParamReader.TextOf(p, "stylesheet");
            if (string.IsNullOrEmpty(stylesheet)) return UcliToolResult.Fail("'stylesheet' parameter is required.");
            if (!AssetPaths.TryNormalize(stylesheet, out stylesheet)) return UcliToolResult.Fail("Invalid stylesheet path: contains traversal sequences.");
            if (!stylesheet.EndsWith(Uss, StringComparison.OrdinalIgnoreCase)) return UcliToolResult.Fail("'stylesheet' must point to a .uss file.");
            var disk = ProjectFiles.DiskPath(path);
            if (!File.Exists(disk)) return UcliToolResult.Fail($"UXML file not found: {path}");

            var contents = File.ReadAllText(disk, Encoding.UTF8);
            if (UxmlText.LinksStylesheet(contents, stylesheet))
            {
                return UcliToolResult.Ok(new JObject { ["path"] = path, ["stylesheet"] = stylesheet, ["alreadyLinked"] = true }, $"Stylesheet already linked in '{path}'.");
            }
            var linked = UxmlText.WithStylesheet(contents, stylesheet);
            if (linked == null) return UcliToolResult.Fail("Could not find insertion point. Ensure UXML has a root <ui:UXML> or <UXML> element.");
            File.WriteAllText(disk, linked, NoBom);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return UcliToolResult.Ok(new JObject { ["path"] = path, ["stylesheet"] = stylesheet }, $"Linked stylesheet '{stylesheet}' to '{path}'.");
        }

        private static UcliToolResult Write(string path, string disk, string contents, string verb)
        {
            var warnings = new List<string>();
            var isUxml = path.EndsWith(Uxml, StringComparison.OrdinalIgnoreCase);
            if (isUxml)
            {
                var invalid = UxmlText.Validate(contents, warnings);
                if (invalid != null) return UcliToolResult.Fail($"UXML validation failed — file was NOT {(verb == "Created" ? "written" : "updated")}. {invalid}");
                contents = UxmlText.WithEditorExtensionMode(contents);
            }
            AssetPaths.EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
            File.WriteAllText(disk, contents, NoBom);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            if (isUxml && AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.VisualTreeAsset>(path) == null)
            {
                warnings.Add("Unity failed to parse the UXML file. The file was written but UI Builder will not be able to open it. Check the console for details.");
            }
            var data = new JObject { ["path"] = path };
            if (warnings.Count == 0) return UcliToolResult.Ok(data, $"{verb} {Extension(path)} file at {path}");
            data["validationWarnings"] = new JArray(warnings);
            return UcliToolResult.Ok(data, $"{verb} {Extension(path)} file at {path} with {warnings.Count} warning(s)");
        }

        private static IEnumerable<JToken> Found(string filter, string type, string[] folders)
        {
            foreach (var guid in AssetDatabase.FindAssets(filter, folders))
            {
                var assetPath = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(assetPath)) continue;
                yield return new JObject { ["path"] = assetPath, ["type"] = type, ["name"] = Path.GetFileName(assetPath) };
            }
        }

        private static bool Wants(string filter, params string[] names) =>
            string.IsNullOrEmpty(filter) || names.Any(name => name.Equals(filter, StringComparison.OrdinalIgnoreCase));

        private static string Extension(string path) => Path.GetExtension(path).TrimStart('.');

        private static bool TryPath(JObject p, out string path, out UcliToolResult failure)
        {
            path = null;
            failure = null;
            var raw = ParamReader.TextOf(p, "path");
            if (string.IsNullOrEmpty(raw))
            {
                failure = UcliToolResult.Fail("'path' parameter is required.");
                return false;
            }
            if (!AssetPaths.TryNormalize(raw, out path))
            {
                failure = UcliToolResult.Fail("Invalid path: contains traversal sequences.");
                return false;
            }
            var extension = Path.GetExtension(path);
            if (!extension.Equals(Uxml, StringComparison.OrdinalIgnoreCase) && !extension.Equals(Uss, StringComparison.OrdinalIgnoreCase))
            {
                failure = UcliToolResult.Fail($"Invalid file extension '{extension}'. Must be .uxml or .uss.");
                return false;
            }
            if (path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) return true;
            failure = UcliToolResult.Fail($"Path '{path}' must be under Assets/.");
            return false;
        }

        private static bool TryContents(JObject p, out string contents, out UcliToolResult failure)
        {
            failure = null;
            contents = ParamReader.TextOf(p, "contents");
            if (ParamReader.FlagOf(p, "contents_encoded") != true) return true;
            var encoded = ParamReader.TextOf(p, "encoded_contents");
            if (string.IsNullOrEmpty(encoded)) return true;
            try
            {
                contents = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
                return true;
            }
            catch (FormatException)
            {
                failure = UcliToolResult.Fail("Parameter 'encodedContents' must be valid base64 when 'contentsEncoded' is true.");
                return false;
            }
        }
    }
}
