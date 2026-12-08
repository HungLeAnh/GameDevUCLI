using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `scopedRegistries` list of a Packages/manifest.json file.</summary>
    internal static class PackageRegistries
    {
        public const string ManifestMissing = "Packages/manifest.json not found.";

        public static JArray List(string manifestPath)
        {
            var manifest = JObject.Parse(File.ReadAllText(manifestPath));
            var registries = manifest["scopedRegistries"] as JArray ?? new JArray();
            return new JArray(registries.Select(entry => new JObject
            {
                ["name"] = entry["name"]?.ToString(),
                ["url"] = entry["url"]?.ToString(),
                ["scopes"] = new JArray((entry["scopes"] as JArray)?.Select(scope => scope.ToString()) ?? Enumerable.Empty<string>()),
            }));
        }

        /// <summary>Appends a registry; returns an error text when one with that name or URL exists.</summary>
        public static string Add(string manifestPath, string name, string url, string[] scopes)
        {
            var manifest = JObject.Parse(File.ReadAllText(manifestPath));
            var registries = manifest["scopedRegistries"] as JArray;
            if (registries == null)
            {
                registries = new JArray();
                manifest["scopedRegistries"] = registries;
            }
            if (registries.Any(entry => string.Equals(entry["name"]?.ToString(), name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry["url"]?.ToString(), url, StringComparison.OrdinalIgnoreCase)))
            {
                return $"A registry with name '{name}' or URL '{url}' already exists.";
            }
            registries.Add(new JObject { ["name"] = name, ["url"] = url, ["scopes"] = new JArray(scopes) });
            Write(manifestPath, manifest);
            return null;
        }

        /// <summary>Removes the first registry matching the name or the URL; returns the removed name, or null with an error text.</summary>
        public static string Remove(string manifestPath, string name, string url, out string error)
        {
            error = null;
            var manifest = JObject.Parse(File.ReadAllText(manifestPath));
            var registries = manifest["scopedRegistries"] as JArray;
            if (registries == null || registries.Count == 0)
            {
                error = "No scoped registries configured.";
                return null;
            }
            var match = registries.FirstOrDefault(entry =>
                (!string.IsNullOrEmpty(name) && string.Equals(entry["name"]?.ToString(), name, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrEmpty(url) && string.Equals(entry["url"]?.ToString(), url, StringComparison.OrdinalIgnoreCase)));
            if (match == null)
            {
                error = $"No registry found matching {(!string.IsNullOrEmpty(name) ? $"name '{name}'" : $"URL '{url}'")}.";
                return null;
            }
            var removed = match["name"]?.ToString();
            registries.Remove(match);
            if (registries.Count == 0) manifest.Remove("scopedRegistries");
            Write(manifestPath, manifest);
            return removed;
        }

        /// <summary>
        /// Writes the manifest back with the line endings it had (CRLF or LF, and its final line break, if any): written to
        /// a temp file beside it first, then moved over it, so a failed write never leaves half a manifest.
        /// </summary>
        private static void Write(string manifestPath, JObject manifest)
        {
            var original = File.ReadAllText(manifestPath);
            var eol = original.Contains("\r\n") ? "\r\n" : "\n";
            var text = manifest.ToString(Formatting.Indented).Replace("\r\n", "\n").Replace("\n", eol);
            if (original.EndsWith("\n")) text += eol;
            var temp = manifestPath + ".ucli-tmp";
            File.WriteAllText(temp, text);
            try
            {
                File.Replace(temp, manifestPath, null);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
