using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Ucli.Editor
{
    /// <summary>
    /// Logic of the wire types `asset.deps` and `asset.refs` (UcliOwnTools adds the action): deps | refs.
    /// deps: path, recursive (bool). Lists what the asset depends on (AssetDatabase.GetDependencies).
    /// refs: path, in (`t:Prefab|t:Scene`, optional filter), limit. Lists text-serialized assets whose YAML
    /// mentions the asset's GUID, as `path` or `path xN` when it appears more than once.
    /// </summary>
    public static class UcliAssetsOps
    {
        // FindAssets("") enumerates every asset and made the Editor drop its bridge connection on a large project.
        private static readonly string[] DefaultTypeFilters =
        {
            "t:Prefab", "t:Scene", "t:ScriptableObject", "t:Material", "t:AnimationClip",
            "t:RuntimeAnimatorController", "t:SpriteAtlas", "t:AudioMixer", "t:PhysicMaterial",
        };
        private static readonly byte[] YamlHeader = Encoding.ASCII.GetBytes("%YAML");
        private static readonly HashSet<string> TextSerializedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".prefab", ".unity", ".asset", ".mat", ".controller", ".anim", ".overridecontroller", ".playable",
            ".mixer", ".physicmaterial", ".physicsmaterial2d", ".spriteatlas", ".lighting", ".flare", ".guiskin",
            ".rendertexture", ".cubemap", ".signal", ".shadergraph", ".uxml", ".uss", ".preset", ".brush",
        };

        public static UcliToolResult Run(JObject @params)
        {
            var action = UcliToolArgs.Action(@params);
            var path = @params?["path"]?.ToString();
            if (string.IsNullOrWhiteSpace(path)) return UcliToolResult.Fail("path is required");
            if (string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path))) return UcliToolResult.Fail($"no asset at '{path}'");
            var limit = UcliToolArgs.Limit(@params);
            switch (action)
            {
                case "deps": return Dependencies(path, @params["recursive"]?.Value<bool>() ?? false, limit);
                case "refs": return References(path, @params["in"]?.ToString(), limit);
                default: return UcliToolResult.Fail(UcliToolArgs.UnknownAction(action, "deps|refs"));
            }
        }

        private static UcliToolResult Dependencies(string path, bool recursive, int limit)
        {
            var found = AssetDatabase.GetDependencies(path, recursive).Where(p => p != path).ToList();
            return UcliToolResult.Items(found, limit);
        }

        private static UcliToolResult References(string path, string filter, int limit)
        {
            var needle = Encoding.ASCII.GetBytes("guid: " + AssetDatabase.AssetPathToGUID(path));
            var lines = new List<string>();
            foreach (var candidate in CandidatePaths(filter))
            {
                if (candidate == path || !TextSerializedExtensions.Contains(Path.GetExtension(candidate))) continue;
                if (!IsYamlFile(candidate)) continue;
                var count = CountOccurrences(File.ReadAllBytes(candidate), needle);
                if (count > 0) lines.Add(count == 1 ? candidate : $"{candidate} x{count}");
            }
            return UcliToolResult.Items(lines, limit);
        }

        private static bool IsYamlFile(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                var header = new byte[YamlHeader.Length];
                return stream.Read(header, 0, header.Length) == header.Length && header.SequenceEqual(YamlHeader);
            }
        }

        private static IEnumerable<string> CandidatePaths(string filter)
        {
            var filters = string.IsNullOrWhiteSpace(filter)
                ? DefaultTypeFilters
                : filter.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Select(f => f.Trim()).ToArray();
            return filters.SelectMany(f => AssetDatabase.FindAssets(f)).Distinct().Select(AssetDatabase.GUIDToAssetPath);
        }

        private static int CountOccurrences(byte[] haystack, byte[] needle)
        {
            var count = 0;
            for (var start = 0; start <= haystack.Length - needle.Length; start++)
            {
                if (haystack[start] != needle[0]) continue;
                var matched = 1;
                while (matched < needle.Length && haystack[start + matched] == needle[matched]) matched++;
                if (matched == needle.Length) { count++; start += needle.Length - 1; }
            }
            return count;
        }
    }
}
