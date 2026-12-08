using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Unpacks a model archive (a library download or a local .zip) without trusting it: entries that would land outside
    /// the target folder (`..`, rooted paths) are skipped, and so is every file whose extension is not an inert model or
    /// texture type (no scripts, assemblies or asmdefs can reach Assets/). Returns the files written.
    /// </summary>
    internal static class SafeZipExtractor
    {
        public static readonly HashSet<string> AllowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".gltf", ".glb", ".bin", ".fbx", ".obj", ".mtl",
            ".png", ".jpg", ".jpeg", ".tga", ".bmp", ".tif", ".tiff", ".webp", ".exr", ".hdr", ".ktx", ".ktx2", ".basis", ".dds",
        };

        /// <summary>At most this many bytes are written in total (an archive bomb stops there).</summary>
        public const long MaxTotalBytes = 1L << 30;

        public static List<string> ExtractTo(string zipPath, string targetFolder)
        {
            var written = new List<string>();
            var root = Path.GetFullPath(targetFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                       + Path.DirectorySeparatorChar;
            long total = 0;
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue; // a folder entry
                    var relative = entry.FullName.Replace('\\', '/');
                    if (relative.StartsWith("/") || relative.Contains(":") || Array.IndexOf(relative.Split('/'), "..") >= 0) continue;
                    if (!AllowedExtensions.Contains(Path.GetExtension(relative))) continue;
                    var destination = Path.GetFullPath(Path.Combine(root, relative));
                    if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                    total += entry.Length;
                    if (total > MaxTotalBytes) throw new InvalidDataException("the archive unpacks to more than 1 GB");
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    entry.ExtractToFile(destination, false);
                    written.Add(destination);
                }
            }
            return written;
        }
    }
}
