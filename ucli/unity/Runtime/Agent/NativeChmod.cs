using System;
using System.Runtime.InteropServices;

namespace Ucli
{
    /// <summary>
    /// chmod(2) for <see cref="PrivateFiles"/> (Mono has no File.SetUnixFileMode). Editor only: libc is found as
    /// `libc` (Mono maps it per OS), else by its macOS or Linux file name. Players never call it.
    /// </summary>
    internal static class NativeChmod
    {
        /// <summary>True in an Editor on macOS or Linux.</summary>
        public static bool IsAvailable
        {
            get
            {
#if UNITY_EDITOR
                var platform = Environment.OSVersion.Platform;
                return platform == PlatformID.Unix || platform == PlatformID.MacOSX;
#else
                return false;
#endif
            }
        }

        /// <summary>Whether <paramref name="mode"/> was set on <paramref name="path"/>.</summary>
        public static bool Set(string path, int mode)
        {
#if UNITY_EDITOR
            Func<string, uint, int>[] candidates = { LibC, LibSystem, LibCSo6 };
            foreach (var chmod in candidates)
            {
                try
                {
                    return chmod(path, (uint)mode) == 0;
                }
                catch (DllNotFoundException)
                {
                    // try the next name
                }
                catch (EntryPointNotFoundException)
                {
                    // try the next name
                }
            }
#endif
            return false;
        }

#if UNITY_EDITOR
        [DllImport("libc", EntryPoint = "chmod", SetLastError = true)]
        private static extern int LibC(string path, uint mode);

        [DllImport("/usr/lib/libSystem.dylib", EntryPoint = "chmod", SetLastError = true)]
        private static extern int LibSystem(string path, uint mode);

        [DllImport("libc.so.6", EntryPoint = "chmod", SetLastError = true)]
        private static extern int LibCSo6(string path, uint mode);
#endif
    }
}
