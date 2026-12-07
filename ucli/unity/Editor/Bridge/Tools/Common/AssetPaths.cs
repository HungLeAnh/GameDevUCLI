using System;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Asset paths a client sends: forward slashes, inside Assets/ or Packages/, never leaving the project.</summary>
    internal static class AssetPaths
    {
        private const string AssetsRoot = "Assets/";
        private const string PackagesRoot = "Packages/";

        /// <summary>
        /// False for an empty path or one with a `..` segment. A path that names neither Assets/ nor Packages/ is read
        /// as relative to Assets/.
        /// </summary>
        public static bool TryNormalize(string raw, out string path)
        {
            path = null;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            var candidate = raw.Trim().Replace('\\', '/');
            if (Array.IndexOf(candidate.Split('/'), "..") >= 0) return false;
            var isProjectPath = candidate.StartsWith(AssetsRoot, StringComparison.OrdinalIgnoreCase)
                                || candidate.StartsWith(PackagesRoot, StringComparison.OrdinalIgnoreCase);
            path = isProjectPath ? candidate : AssetsRoot + candidate.TrimStart('/');
            return true;
        }
    }
}
