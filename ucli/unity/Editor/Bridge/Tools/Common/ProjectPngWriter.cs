using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Writes a captured PNG into the project: the folder must be an Assets/ path (no drive, no `..`), is made through the
    /// AssetDatabase, and the file is imported once written. Used by `cam screenshot` and `uitk render-ui`.
    /// </summary>
    internal static class ProjectPngWriter
    {
        public const string DefaultFolder = "Assets/Screenshots";
        private const string AssetsRoot = "Assets";

        /// <summary>
        /// Null on success, with the asset path and the absolute path written; else the error text. An empty folder is
        /// <see cref="DefaultFolder"/>, an empty file name is <paramref name="defaultName"/>; the name always ends `.png`.
        /// </summary>
        public static string TryWrite(byte[] png, string folder, string fileName, string defaultName, out string assetPath, out string fullPath)
        {
            assetPath = null;
            fullPath = null;
            var requested = string.IsNullOrWhiteSpace(folder) ? DefaultFolder : folder.Trim();
            var name = string.IsNullOrWhiteSpace(fileName) ? defaultName : Path.GetFileName(fileName.Trim().Replace('\\', '/'));
            if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) name += ".png";
            if (!TryAssetsFolder(requested, out var target))
            {
                return $"Output folder '{requested}' must be a folder under Assets/ (no drive letter, no '..').";
            }
            if (!AssetPaths.TryNormalize(target + "/" + name, out var candidate) || name == ".png")
            {
                return $"Invalid file name '{fileName}'.";
            }
            AssetPaths.EnsureFolder(target);
            assetPath = candidate;
            fullPath = Path.Combine(ProjectRoot(), candidate).Replace('\\', '/');
            File.WriteAllBytes(fullPath, png);
            AssetDatabase.ImportAsset(candidate, ImportAssetOptions.ForceSynchronousImport);
            return null;
        }

        /// <summary>The absolute path of a folder <see cref="TryWrite"/> would write to (the default when none is given).</summary>
        public static string FullFolder(string folder = null) =>
            Path.GetFullPath(Path.Combine(ProjectRoot(), string.IsNullOrWhiteSpace(folder) ? DefaultFolder : folder)).Replace('\\', '/');

        private static bool TryAssetsFolder(string requested, out string folder)
        {
            folder = null;
            if (!AssetPaths.TryNormalize(requested, out var normalized)) return false;
            normalized = normalized.TrimEnd('/');
            var underAssets = normalized.Equals(AssetsRoot, StringComparison.OrdinalIgnoreCase)
                              || normalized.StartsWith(AssetsRoot + "/", StringComparison.OrdinalIgnoreCase);
            if (!underAssets) return false;
            folder = AssetsRoot + normalized.Substring(AssetsRoot.Length);
            return true;
        }

        private static string ProjectRoot() => Path.GetDirectoryName(Application.dataPath);
    }
}
