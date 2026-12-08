using System;
using System.IO;
using System.Text;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Where `gen` writes into the project: a folder under Assets/ (default `Assets/Generated/<subfolder>`) and a file
    /// name made safe and unique there. Pure path logic; the caller creates folders through the AssetDatabase.
    /// </summary>
    internal static class GenOutputPaths
    {
        public const string DefaultRoot = "Assets/Generated";
        public const string OutsideAssetsError = "'output_folder' must resolve under the project's Assets folder.";
        public const int MaxNameLength = 48;

        /// <summary>
        /// The project folder to write into: <paramref name="requested"/> when given (it must be Assets/ or below it, no
        /// `..`), else the default root's <paramref name="subfolder"/>. False with <paramref name="error"/> otherwise.
        /// </summary>
        public static bool TryResolveFolder(string requested, string subfolder, out string folder, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(requested))
            {
                folder = DefaultRoot + "/" + subfolder;
                return true;
            }
            folder = null;
            if (Path.IsPathRooted(requested.Trim()) && !requested.Trim().StartsWith("Assets", StringComparison.OrdinalIgnoreCase))
            {
                error = OutsideAssetsError;
                return false;
            }
            if (!AssetPaths.TryNormalize(requested, out var normalised)
                || !(normalised.Equals("Assets", StringComparison.OrdinalIgnoreCase)
                     || normalised.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)))
            {
                error = OutsideAssetsError;
                return false;
            }
            folder = normalised.TrimEnd('/');
            return true;
        }

        /// <summary>
        /// A file-name stem from free text (a name or a prompt): letters, digits, `_` and `-`, spaces as `_`, at most
        /// <see cref="MaxNameLength"/> characters; <paramref name="fallback"/> when nothing usable is left.
        /// </summary>
        public static string SafeStem(string raw, string fallback = "asset")
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            var builder = new StringBuilder();
            foreach (var c in raw.Trim())
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-') builder.Append(c);
                else if (c == ' ') builder.Append('_');
                if (builder.Length >= MaxNameLength) break;
            }
            var stem = builder.ToString().Trim('_', '-');
            return stem.Length == 0 ? fallback : stem;
        }

        /// <summary>`folder/stem.ext`, or `folder/stem_1.ext`, `_2`… when the name is taken (<paramref name="exists"/> answers).</summary>
        public static string UniqueFile(string folder, string stem, string extension, Func<string, bool> exists)
        {
            var ext = "." + (extension ?? string.Empty).TrimStart('.').ToLowerInvariant();
            var candidate = folder + "/" + stem + ext;
            for (var n = 1; exists(candidate); n++) candidate = folder + "/" + stem + "_" + n + ext;
            return candidate;
        }
    }
}
