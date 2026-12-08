using System.IO;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Texture image files in the project: pixels written as PNG or JPG and imported, and read back.</summary>
    internal static class TextureFiles
    {
        /// <summary>
        /// Writes the pixels to the asset path (JPG for `.jpg` / `.jpeg`, PNG for anything else), creating its folders, and
        /// imports it. Null when it worked, else the reason.
        /// </summary>
        public static string Save(string assetPath, Color32[] pixels, int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(pixels);
                texture.Apply();
                var extension = Path.GetExtension(assetPath).ToLowerInvariant();
                var bytes = extension == ".jpg" || extension == ".jpeg" ? texture.EncodeToJPG() : texture.EncodeToPNG();
                if (bytes == null || bytes.Length == 0) return $"Failed to encode texture for '{assetPath}'";
                AssetPaths.EnsureFolder(Path.GetDirectoryName(assetPath).Replace('\\', '/'));
                File.WriteAllBytes(ProjectFiles.DiskPath(assetPath), bytes);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
                return null;
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        /// <summary>Reads an image file (an asset path, or an absolute / project-relative file path) into pixels; false when it is missing or not an image.</summary>
        public static bool TryLoad(string file, out Color32[] pixels, out int width, out int height)
        {
            pixels = null;
            width = height = 0;
            var disk = Path.IsPathRooted(file) ? file : ProjectFiles.DiskPath(file);
            if (!File.Exists(disk)) return false;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(disk))) return false;
                pixels = texture.GetPixels32();
                width = texture.width;
                height = texture.height;
                return true;
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }
    }
}
