using System;
using System.IO;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// A local reference image (`--image-path`): it must be a file under the project's Assets/ folder with an image
    /// extension, and no larger than the providers accept (20 MB). Providers get it as a `data:` URI or as bytes.
    /// </summary>
    internal static class GenLocalImage
    {
        public const long MaxBytes = 20L * 1024 * 1024;
        public const string OutsideAssetsError = "image_path must point to a file under the project's Assets folder.";

        private static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".webp", ".gif" };

        /// <summary>
        /// The absolute path of <paramref name="path"/> (`Assets/...`, or an absolute path inside the project's Assets
        /// folder), or false with MCP's error text.
        /// </summary>
        public static bool TryResolve(string path, Func<string, string> toAbsolute, out string absolute, out string error)
        {
            absolute = null;
            error = null;
            if (string.IsNullOrWhiteSpace(path))
            {
                error = "image_path is empty.";
                return false;
            }
            var assetsRoot = toAbsolute("Assets");
            string candidate;
            var trimmed = path.Trim().Replace('\\', '/');
            if (Array.IndexOf(trimmed.Split('/'), "..") >= 0)
            {
                error = OutsideAssetsError;
                return false;
            }
            if (trimmed.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) candidate = toAbsolute(trimmed);
            else if (Path.IsPathRooted(trimmed)) candidate = Path.GetFullPath(trimmed);
            else candidate = null;
            if (candidate == null || !IsInside(candidate, assetsRoot))
            {
                error = OutsideAssetsError;
                return false;
            }
            if (!File.Exists(candidate))
            {
                error = $"Source image not found: {path}";
                return false;
            }
            var extension = Path.GetExtension(candidate);
            if (Array.IndexOf(Extensions, extension.ToLowerInvariant()) < 0)
            {
                error = $"Unsupported image type '{extension}'. Use .png, .jpg, .jpeg, .webp, or .gif.";
                return false;
            }
            if (new FileInfo(candidate).Length > MaxBytes)
            {
                error = "Source image is larger than 20 MB (the providers' limit).";
                return false;
            }
            absolute = candidate;
            return true;
        }

        /// <summary>`data:<mime>;base64,...` of a resolved image.</summary>
        public static string ToDataUri(string absolute) =>
            "data:" + MimeOf(absolute) + ";base64," + Convert.ToBase64String(File.ReadAllBytes(absolute));

        public static string MimeOf(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".png": return "image/png";
                case ".jpg":
                case ".jpeg": return "image/jpeg";
                case ".webp": return "image/webp";
                case ".gif": return "image/gif";
                default: return "application/octet-stream";
            }
        }

        private static bool IsInside(string path, string root)
        {
            var full = Path.GetFullPath(path).Replace('\\', '/');
            var rootFull = Path.GetFullPath(root).Replace('\\', '/').TrimEnd('/') + "/";
            return full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase);
        }
    }
}
