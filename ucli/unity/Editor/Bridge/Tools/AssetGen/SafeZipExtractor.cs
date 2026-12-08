using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Unpacks a model archive (a library download or a local .zip) without trusting it: entries that would land outside
    /// the target folder (`..`, rooted paths) are skipped, and so is every file whose extension is not an inert model or
    /// texture type (no scripts, assemblies or asmdefs can reach Assets/). Every destination is checked before a byte is
    /// written: a file that already exists, or two entries for one file, stop the extraction with nothing written. The
    /// cap counts the bytes actually written, not what the archive declares; going over it (or any other failure)
    /// removes what this call wrote. Returns the files written.
    /// </summary>
    internal static class SafeZipExtractor
    {
        /// <summary>Model files and their side files, then image formats (8-bit, HDR, GPU-compressed).</summary>
        public static readonly HashSet<string> AllowedExtensions = new HashSet<string>(
            new[]
            {
                ".bin", ".fbx", ".glb", ".gltf", ".mtl", ".obj",
                ".bmp", ".jpeg", ".jpg", ".png", ".tga", ".tif", ".tiff", ".webp",
                ".exr", ".hdr",
                ".basis", ".dds", ".ktx", ".ktx2",
            },
            StringComparer.OrdinalIgnoreCase);

        /// <summary>At most this many bytes are written in total (an archive bomb stops there).</summary>
        public const long MaxTotalBytes = 1L << 30;

        public static List<string> ExtractTo(string zipPath, string targetFolder, long maxTotalBytes = MaxTotalBytes)
        {
            var written = new List<string>();
            var createdFolders = new List<string>();
            var root = Path.GetFullPath(targetFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                       + Path.DirectorySeparatorChar;
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                var plan = Plan(archive, root);
                try
                {
                    long total = 0;
                    var buffer = new byte[81920];
                    foreach (var (entry, destination) in plan)
                    {
                        CreateFolder(Path.GetDirectoryName(destination), createdFolders);
                        using (var source = entry.Open())
                        using (var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write))
                        {
                            written.Add(destination);
                            int read;
                            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                total += read;
                                if (total > maxTotalBytes)
                                    throw new InvalidDataException($"the archive unpacks to more than {SizeText(maxTotalBytes)}");
                                target.Write(buffer, 0, read);
                            }
                        }
                    }
                }
                catch
                {
                    Undo(written, createdFolders);
                    throw;
                }
            }
            return written;
        }

        /// <summary>The entries to write and where; throws before anything is written when a destination is taken.</summary>
        private static List<(ZipArchiveEntry entry, string destination)> Plan(ZipArchive archive, string root)
        {
            var plan = new List<(ZipArchiveEntry, string)>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue; // a folder entry
                var relative = entry.FullName.Replace('\\', '/');
                if (relative.StartsWith("/") || relative.Contains(":") || Array.IndexOf(relative.Split('/'), "..") >= 0) continue;
                if (!AllowedExtensions.Contains(Path.GetExtension(relative))) continue;
                var destination = Path.GetFullPath(Path.Combine(root, relative));
                if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                if (!seen.Add(destination)) throw new IOException($"the archive holds '{relative}' more than once");
                if (File.Exists(destination) || Directory.Exists(destination))
                    throw new IOException($"'{relative}' already exists in the target folder; nothing was unpacked");
                plan.Add((entry, destination));
            }
            return plan;
        }

        private static void CreateFolder(string folder, List<string> created)
        {
            if (Directory.Exists(folder)) return;
            CreateFolder(Path.GetDirectoryName(folder), created);
            Directory.CreateDirectory(folder);
            created.Add(folder);
        }

        private static void Undo(List<string> written, List<string> createdFolders)
        {
            foreach (var file in written)
            {
                try { if (File.Exists(file)) File.Delete(file); } catch (IOException) { /* best effort */ }
            }
            for (var i = createdFolders.Count - 1; i >= 0; i--)
            {
                try { Directory.Delete(createdFolders[i], false); } catch (IOException) { /* not empty or gone */ }
            }
        }

        private static string SizeText(long bytes) =>
            bytes == 1L << 30 ? "1 GB" : bytes.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes";
    }
}
