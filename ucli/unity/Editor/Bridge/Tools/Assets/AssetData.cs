using System;
using System.Globalization;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The description every `asset` command answers for an asset: `{path, guid, assetType, name, fileName, isFolder,
    /// instanceID, lastWriteTimeUtc, previewBase64, previewWidth, previewHeight}` (the key order and types of the goldens).
    /// </summary>
    internal static class AssetData
    {
        private const string RoundTripFormat = "o";

        /// <summary>True when something is at the path: an imported asset or folder, or a file just written that is not imported yet.</summary>
        public static bool Exists(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            // The database keeps answering a GUID for a path that was just deleted, so the disk decides (a package's files
            // are not under the project folder: those the database knows).
            var disk = DiskPath(path);
            if (File.Exists(disk) || Directory.Exists(disk)) return true;
            return path.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase)
                   && (!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path)) || AssetDatabase.IsValidFolder(path));
        }

        /// <summary>The asset at <paramref name="path"/> as JSON, or null when nothing is there.</summary>
        public static JObject Describe(string path, bool withPreview = false)
        {
            if (!Exists(path)) return null;
            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            string previewBase64 = null;
            var previewWidth = 0;
            var previewHeight = 0;
            if (withPreview && asset != null) TryPreview(asset, out previewBase64, out previewWidth, out previewHeight);

            return new JObject
            {
                ["path"] = path,
                ["guid"] = AssetDatabase.AssetPathToGUID(path),
                ["assetType"] = AssetDatabase.GetMainAssetTypeAtPath(path)?.FullName ?? "Unknown",
                ["name"] = Path.GetFileNameWithoutExtension(path),
                ["fileName"] = Path.GetFileName(path),
                ["isFolder"] = AssetDatabase.IsValidFolder(path),
                ["instanceID"] = asset == null ? 0 : ObjectIds.Of(asset),
                ["lastWriteTimeUtc"] = File.GetLastWriteTimeUtc(DiskPath(path)).ToString(RoundTripFormat, CultureInfo.InvariantCulture),
                ["previewBase64"] = previewBase64 == null ? JValue.CreateNull() : new JValue(previewBase64),
                ["previewWidth"] = previewWidth,
                ["previewHeight"] = previewHeight,
            };
        }

        /// <summary>The file or folder an asset path names, on disk.</summary>
        public static string DiskPath(string assetPath) => Path.Combine(ProjectRoot, assetPath);

        public static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

        /// <summary>
        /// A PNG of the asset's preview. Unity builds previews in the background, so the first ask can find none: the caller
        /// then gets no preview (size 0) and can ask again.
        /// </summary>
        private static void TryPreview(UnityEngine.Object asset, out string base64, out int width, out int height)
        {
            base64 = null;
            width = 0;
            height = 0;
            var preview = AssetPreview.GetAssetPreview(asset);
            if (preview == null) return;
            var target = RenderTexture.GetTemporary(preview.width, preview.height);
            var previous = RenderTexture.active;
            Texture2D readable = null;
            try
            {
                Graphics.Blit(preview, target);
                RenderTexture.active = target;
                readable = new Texture2D(preview.width, preview.height, TextureFormat.RGB24, false);
                readable.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                readable.Apply();
                var png = readable.EncodeToPNG();
                if (png == null || png.Length == 0) return;
                base64 = Convert.ToBase64String(png);
                width = readable.width;
                height = readable.height;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                if (readable != null) UnityEngine.Object.DestroyImmediate(readable);
            }
        }
    }
}
