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

        private const string RegistriesKey = "scopedRegistries";

        public static JArray List(string manifestPath)
        {
            var registries = RegistriesOf(ReadManifest(manifestPath), false) ?? new JArray();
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
            var manifest = ReadManifest(manifestPath);
            var registries = RegistriesOf(manifest, true);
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
            var manifest = ReadManifest(manifestPath);
            var registries = RegistriesOf(manifest, false);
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
            if (registries.Count == 0) manifest.Remove(RegistriesKey);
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

        private static JObject ReadManifest(string manifestPath) => JObject.Parse(File.ReadAllText(manifestPath));

        /// <summary>The manifest's registry list; when it has none (or not a list), a new empty one put in place if asked, else null.</summary>
        private static JArray RegistriesOf(JObject manifest, bool putInPlace)
        {
            if (manifest[RegistriesKey] is JArray registries) return registries;
            if (!putInPlace) return null;
            registries = new JArray();
            manifest[RegistriesKey] = registries;
            return registries;
        }
    }
}
