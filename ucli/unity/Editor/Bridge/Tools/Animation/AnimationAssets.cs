using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Finding, creating and saving the `.anim` and `.controller` assets the `anim` commands work on.</summary>
    internal static class AnimationAssets
    {
        public const string ClipExtension = ".anim";
        public const string ControllerExtension = ".controller";
        public const string InvalidPath = "Invalid asset path";

        /// <summary>
        /// The asset path in <paramref name="key"/>, normalised to Assets/ or Packages/ and given <paramref name="extension"/>
        /// when it lacks it (null leaves the path as given).
        /// </summary>
        public static bool TryPath(JObject p, string key, string extension, string requiredMessage, out string path, out UcliToolResult failure)
        {
            path = null;
            failure = null;
            var raw = ParamReader.TextOf(p, key);
            if (string.IsNullOrEmpty(raw))
            {
                failure = UcliToolResult.Fail(requiredMessage ?? $"'{key}' is required");
                return false;
            }
            if (!AssetPaths.TryNormalize(raw, out path))
            {
                failure = UcliToolResult.Fail(InvalidPath);
                return false;
            }
            if (extension != null && !path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) path += extension;
            return true;
        }

        /// <summary>The asset of type <typeparamref name="T"/> at the path in <paramref name="key"/>; the failure names the path when there is none.</summary>
        public static bool TryLoad<T>(JObject p, string key, string label, out T asset, out string path, out UcliToolResult failure)
            where T : UnityEngine.Object
        {
            asset = null;
            if (!TryPath(p, key, null, null, out path, out failure)) return false;
            asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null) return true;
            failure = UcliToolResult.Fail($"{label} not found at '{path}'");
            return false;
        }

        /// <summary>Makes the folders of an asset path through the AssetDatabase.</summary>
        public static void EnsureFolderOf(string assetPath)
        {
            var folder = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(folder)) AssetPaths.EnsureFolder(folder);
        }

        /// <summary>Marks the asset changed and writes just that asset (never the open scenes).</summary>
        public static void Save(UnityEngine.Object asset)
        {
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
        }
    }
}
