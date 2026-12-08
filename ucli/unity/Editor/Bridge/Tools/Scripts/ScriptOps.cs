using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `script read|create|delete|sha|validate`: C# files under Assets/, named by `name` (no .cs) and `path` (a folder,
    /// default `Scripts`). The file work is plain System.IO; what needs the asset database goes through
    /// <see cref="IScriptStore"/>. Replies carry the `mcpforunity://path/...` uri the goldens show (clients read it).
    /// </summary>
    internal sealed class ScriptOps
    {
        public const string DefaultFolder = "Scripts";
        public const int LargeContents = 10000;
        private const string UriPrefix = "mcpforunity://path/";
        private static readonly Regex Name = new Regex(@"^[a-zA-Z_][a-zA-Z0-9_]*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        private readonly IScriptStore _store;
        private readonly ScriptValidator _validator;
        private readonly string _assetsRoot;

        /// <param name="assetsRoot">The project's Assets folder on disk (the Editor's, unless a test points it elsewhere).</param>
        public ScriptOps(IScriptStore store, ScriptValidator validator, string assetsRoot)
        {
            _store = store;
            _validator = validator;
            _assetsRoot = assetsRoot.Replace('\\', '/').TrimEnd('/');
        }

        /// <summary>The Editor's: the asset database, the CodeDom compiler, the project's Assets folder.</summary>
        public static ScriptOps ForEditor() =>
            new ScriptOps(new AssetDatabaseScriptStore(), new ScriptValidator(ScriptCompiler.Check), Application.dataPath);

        /// <summary>`name`, `path` -> `{uri, path, contents, encodedContents, contentsEncoded}`; a large file also comes base64-encoded.</summary>
        public UcliToolResult Read(JObject p)
        {
            if (!TryLocate(p, out var script, out var failure)) return failure;
            if (!File.Exists(script.FullPath)) return UcliToolResult.Fail($"Script not found at '{script.AssetPath}'.");
            try
            {
                var contents = File.ReadAllText(script.FullPath);
                var large = contents.Length > LargeContents;
                return UcliToolResult.Ok(new JObject
                {
                    ["uri"] = UriPrefix + script.AssetPath,
                    ["path"] = script.AssetPath,
                    ["contents"] = contents,
                    ["encodedContents"] = large ? new JValue(Convert.ToBase64String(Utf8.GetBytes(contents))) : JValue.CreateNull(),
                    ["contentsEncoded"] = large,
                }, $"Script '{Path.GetFileName(script.AssetPath)}' read successfully.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to read script '{script.AssetPath}': {ex.Message}");
            }
        }

        /// <summary>`name`, `path`, `contents`, `scriptType`, `namespace` -> `{uri, scheduledRefresh}`; the file is imported, which starts a compile.</summary>
        public UcliToolResult Create(JObject p)
        {
            if (!TryLocate(p, out var script, out var failure)) return failure;
            if (File.Exists(script.FullPath)) return UcliToolResult.Fail($"Script already exists at '{script.AssetPath}'.");

            var contents = ParamReader.TextOf(p, "contents");
            if (string.IsNullOrEmpty(contents)) contents = ScriptTemplate.Default(script.Name, ParamReader.TextOf(p, "scriptType"), ParamReader.TextOf(p, "namespace"));
            var problems = _validator.Validate(contents, ScriptValidator.Basic);
            if (problems.Count > 0) return Rejected(problems);

            try
            {
                _store.EnsureFolder(script.AssetFolder);
                Directory.CreateDirectory(Path.GetDirectoryName(script.FullPath));
                var temporary = script.FullPath + ".tmp";
                File.WriteAllText(temporary, contents, Utf8);
                File.Move(temporary, script.FullPath);
                _store.Imported(script.AssetPath);
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to create script '{script.AssetPath}': {ex.Message}");
            }
            return UcliToolResult.Ok(new JObject { ["uri"] = UriPrefix + script.AssetPath, ["scheduledRefresh"] = false },
                $"Script '{script.Name}.cs' created successfully at '{script.AssetPath}'.");
        }

        /// <summary>`name`, `path` -> `{deleted: true}`; the script goes to the trash.</summary>
        public UcliToolResult Delete(JObject p)
        {
            if (!TryLocate(p, out var script, out var failure)) return failure;
            if (!File.Exists(script.FullPath)) return UcliToolResult.Fail($"Script not found at '{script.AssetPath}'. Cannot delete.");
            try
            {
                if (!_store.Trash(script.AssetPath)) return UcliToolResult.Fail($"Failed to move script '{script.AssetPath}' to trash. It might be locked or in use.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Error deleting script '{script.AssetPath}': {ex.Message}");
            }
            return UcliToolResult.Ok(new JObject { ["deleted"] = true }, $"Script '{Path.GetFileName(script.AssetPath)}' moved to trash successfully.");
        }

        /// <summary>`name`, `path` -> `{uri, path, sha256, lengthBytes, lastModifiedUtc}`: the SHA-256 of the file's bytes.</summary>
        public UcliToolResult Sha(JObject p)
        {
            if (!TryLocate(p, out var script, out var failure)) return failure;
            if (!File.Exists(script.FullPath)) return UcliToolResult.Fail($"Script not found at '{script.AssetPath}'.");
            try
            {
                var bytes = File.ReadAllBytes(script.FullPath);
                string hash;
                using (var sha = SHA256.Create()) hash = string.Concat(sha.ComputeHash(bytes).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
                return UcliToolResult.Ok(new JObject
                {
                    ["uri"] = UriPrefix + script.AssetPath,
                    ["path"] = script.AssetPath,
                    ["sha256"] = hash,
                    ["lengthBytes"] = bytes.LongLength,
                    ["lastModifiedUtc"] = File.GetLastWriteTimeUtc(script.FullPath).ToString("o", CultureInfo.InvariantCulture),
                }, $"SHA computed for '{script.AssetPath}'.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to compute SHA: {ex.Message}");
            }
        }

        /// <summary>`name`, `path`, `level` (basic|standard|comprehensive|strict) -> `{diagnostics: [{line, col, severity, message}]}`; errors make it a failure that still carries them.</summary>
        public UcliToolResult Validate(JObject p)
        {
            if (!TryLocate(p, out var script, out var failure)) return failure;
            if (!File.Exists(script.FullPath)) return UcliToolResult.Fail($"Script not found at '{script.AssetPath}'.");
            string source;
            try
            {
                source = File.ReadAllText(script.FullPath);
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to read script: {ex.Message}");
            }
            var diagnostics = _validator.Validate(source, ParamReader.TextOf(p, "level"));
            var data = new JObject { ["diagnostics"] = new JArray(diagnostics.Select(d => d.ToJson())) };
            return diagnostics.Any(d => d.IsError) ? UcliToolResult.Fail("Validation failed.", data) : UcliToolResult.Ok(data, "Validation completed.");
        }

        // ---- locating ----

        private static UcliToolResult Rejected(System.Collections.Generic.List<ScriptDiagnostic> problems) =>
            UcliToolResult.Fail("validation_failed", new JObject
            {
                ["status"] = "validation_failed",
                ["diagnostics"] = new JArray(problems.Select(d => (JToken)($"{d.Severity.ToUpperInvariant()}: {d.Message}"))),
            });

        private bool TryLocate(JObject p, out ScriptLocation script, out UcliToolResult failure)
        {
            script = null;
            failure = null;
            var name = ParamReader.TextOf(p, "name");
            if (string.IsNullOrEmpty(name))
            {
                failure = UcliToolResult.Fail("'name' is required.");
                return false;
            }
            if (!Name.IsMatch(name))
            {
                failure = UcliToolResult.Fail($"Invalid script name: '{name}'. Use only letters, numbers, underscores, and don't start with a number.");
                return false;
            }
            var folder = ParamReader.TextOf(p, "path");
            if (!TryFolder(folder, out var assetFolder, out var fullFolder))
            {
                failure = UcliToolResult.Fail($"Invalid path. Target directory must be within 'Assets/'. Provided: '{folder ?? "(null)"}'");
                return false;
            }
            script = new ScriptLocation(name, assetFolder, fullFolder);
            return true;
        }

        /// <summary>
        /// The folder a script lives in, as an Assets/ path and on disk. `Scripts` and `Assets/Scripts` mean the same; a
        /// path that ends in `.cs` means its folder; one that leaves Assets/, or runs through a symlink, is refused.
        /// </summary>
        private bool TryFolder(string raw, out string assetFolder, out string fullFolder)
        {
            assetFolder = null;
            fullFolder = null;
            var relative = (raw ?? DefaultFolder).Replace('\\', '/').Trim();
            if (relative.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) relative = Path.GetDirectoryName(relative)?.Replace('\\', '/') ?? "";
            if (relative.Length == 0) relative = DefaultFolder;
            if (relative.Equals("Assets", StringComparison.OrdinalIgnoreCase)) relative = "";
            else if (relative.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) relative = relative.Substring("Assets/".Length);
            relative = relative.TrimStart('/');

            var full = Path.GetFullPath(Path.Combine(_assetsRoot, relative)).Replace('\\', '/').TrimEnd('/');
            var inside = full.Equals(_assetsRoot, StringComparison.OrdinalIgnoreCase)
                         || full.StartsWith(_assetsRoot + "/", StringComparison.OrdinalIgnoreCase);
            if (!inside || RunsThroughSymlink(full)) return false;
            fullFolder = full;
            assetFolder = ("Assets/" + full.Substring(_assetsRoot.Length).TrimStart('/')).TrimEnd('/');
            return true;
        }

        private bool RunsThroughSymlink(string fullFolder)
        {
            try
            {
                for (var folder = new DirectoryInfo(fullFolder); folder != null; folder = folder.Parent)
                {
                    if (folder.FullName.Replace('\\', '/').TrimEnd('/').Equals(_assetsRoot, StringComparison.OrdinalIgnoreCase)) return false;
                    if (folder.Exists && (folder.Attributes & FileAttributes.ReparsePoint) != 0) return true;
                }
            }
            catch (IOException)
            {
                // a folder that cannot be inspected is not a symlink we can know of
            }
            return false;
        }

        private sealed class ScriptLocation
        {
            public ScriptLocation(string name, string assetFolder, string fullFolder)
            {
                Name = name;
                AssetFolder = assetFolder;
                FullPath = fullFolder + "/" + name + ".cs";
                AssetPath = assetFolder + "/" + name + ".cs";
            }

            public string Name { get; }

            public string AssetFolder { get; }

            public string AssetPath { get; }

            public string FullPath { get; }
        }
    }
}
