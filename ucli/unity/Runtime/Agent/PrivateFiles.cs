using System;
using System.IO;
using System.Text;

namespace Ucli
{
    /// <summary>
    /// Writes the files that hold a token (the bridge's discovery file, the agent's port file) so only their owner can
    /// read them on macOS and Linux: the state folder is made 0700 (when this call creates it, or when it is `.ucli`;
    /// a folder `UCLI_HOME` points at keeps its mode otherwise) and each file 0600 while it is still empty, before the
    /// token goes in. A file that cannot be made owner-only is removed and the write throws: the token is never left
    /// readable. On Windows the profile folder's ACL already keeps other users out, and nothing is changed.
    /// </summary>
    internal sealed class PrivateFiles
    {
        public const int FolderMode = 0x1C0; // 0700
        public const int OwnerOnlyFileMode = 0x180; // 0600

        /// <summary>This process's platform: chmod through libc in an Editor on macOS / Linux, nothing elsewhere.</summary>
        public static readonly PrivateFiles Platform = new PrivateFiles(NativeChmod.IsAvailable, NativeChmod.Set);

        /// <summary>No mode changes: the agent's file in a player's private app storage.</summary>
        public static readonly PrivateFiles None = new PrivateFiles(false, null);

        private readonly bool _isPosix;
        private readonly Func<string, int, bool> _chmod;

        /// <param name="chmod">(path, mode) -> whether the mode was set.</param>
        public PrivateFiles(bool isPosix, Func<string, int, bool> chmod)
        {
            _isPosix = isPosix;
            _chmod = chmod;
        }

        public void EnsureFolder(string folder)
        {
            var existed = Directory.Exists(folder);
            Directory.CreateDirectory(folder);
            var name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (_isPosix && (!existed || name == ".ucli")) _chmod(folder, FolderMode); // best effort: the file mode is what counts
        }

        /// <summary>Creates or truncates <paramref name="path"/>, makes it owner-only, then writes <paramref name="text"/> (UTF-8, no BOM).</summary>
        public void WriteOwnerOnly(string path, string text)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
                {
                    if (_isPosix && !_chmod(path, OwnerOnlyFileMode))
                        throw new IOException($"could not make {path} readable by its owner only; the token was not written");
                    var bytes = new UTF8Encoding(false).GetBytes(text);
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
            catch
            {
                if (File.Exists(path)) File.Delete(path);
                throw;
            }
        }
    }
}
