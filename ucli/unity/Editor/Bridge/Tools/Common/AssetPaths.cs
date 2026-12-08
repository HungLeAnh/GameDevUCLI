using System;
using System.Linq;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Asset paths a client sends: forward slashes, inside Assets/ or Packages/, never leaving the project.</summary>
    internal static class AssetPaths
    {
        private const string AssetsRoot = "Assets/";
        private const string PackagesRoot = "Packages/";

        /// <summary>
        /// False for an empty path, one with a `..` segment, or one with a `:` (a drive letter or URI: outside the project,
        /// and AssetDatabase.CreateFolder would turn `C:` into a stray `Assets/C_` folder). A path that names neither
        /// Assets/ nor Packages/ is read as relative to Assets/.
        /// </summary>
        public static bool TryNormalize(string raw, out string path)
        {
            path = null;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            var candidate = raw.Trim().Replace('\\', '/');
            if (HasParentSegment(candidate) || candidate.IndexOf(':') >= 0) return false;
            var bare = candidate.TrimEnd('/');
            if (bare.Equals("Assets", StringComparison.OrdinalIgnoreCase) || bare.Equals("Packages", StringComparison.OrdinalIgnoreCase))
            {
                path = bare;
                return true;
            }
            var isProjectPath = candidate.StartsWith(AssetsRoot, StringComparison.OrdinalIgnoreCase)
                                || candidate.StartsWith(PackagesRoot, StringComparison.OrdinalIgnoreCase);
            path = isProjectPath ? candidate : AssetsRoot + candidate.TrimStart('/');
            return true;
        }

        /// <summary>
        /// What to answer for a path <see cref="TryNormalize"/> refused: a path whose only fault is a `:` (a drive letter or
        /// URI) gets its own reason; anything else gets the caller's own traversal text, which MCP answers with.
        /// </summary>
        public static string Refusal(string raw, string traversalMessage)
        {
            var candidate = (raw ?? "").Trim().Replace('\\', '/');
            return candidate.IndexOf(':') >= 0 && !HasParentSegment(candidate)
                ? $"Invalid path '{raw}': a ':' (drive letter or URI) points outside the project; use a path under Assets/ or Packages/."
                : traversalMessage;
        }

        private static bool HasParentSegment(string path) => Array.IndexOf(path.Split('/'), "..") >= 0;

        /// <summary>
        /// Makes every missing folder of an Assets/ path through the AssetDatabase (each gets its .meta). A folder made with
        /// Directory.CreateDirectory and filled by a save makes the Editor ask "The open scene(s) have been modified
        /// externally" the next time it is focused.
        /// </summary>
        public static void EnsureFolder(string folder)
        {
            var parts = folder.Trim('/').Split('/');
            var parent = parts[0];
            foreach (var part in parts.Skip(1))
            {
                var path = $"{parent}/{part}";
                if (!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(parent, part);
                parent = path;
            }
        }
    }
}
