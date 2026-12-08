using System;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The folders ucli's own tooling (goldens, live runs) may create and save scenes and assets in. Nothing else in a
    /// game's repo is ever written by a test run or a golden comparison: Slice 4's runs re-serialised a game scene.
    /// </summary>
    internal static class ScratchPaths
    {
        public static readonly string[] Folders = { "Assets/__ucli_golden", "Assets/__ucli_live" };

        /// <summary>True for a folder in <see cref="Folders"/> or anything inside one (case-insensitive, `..` never allowed).</summary>
        public static bool IsScratch(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            var normalised = path.Trim().Replace('\\', '/');
            if (Array.IndexOf(normalised.Split('/'), "..") >= 0) return false;
            foreach (var folder in Folders)
            {
                if (normalised.Equals(folder, StringComparison.OrdinalIgnoreCase)
                    || normalised.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
