using System;
using System.Text.RegularExpressions;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>What a package argument names: a registry name (with or without `@version`), a git URL or a `file:` path.</summary>
    internal static class PackageIdentifiers
    {
        private static readonly string[] UrlSchemes = { "https", "http", "git", "ssh" };

        private static readonly Regex ValidName = new Regex(@"^[a-z][a-z0-9._-]*(\.[a-z0-9._-]+)+$");

        /// <summary>Checks the identifier; fills the form to hand to the Package Manager and a warning for a git or file source.</summary>
        public static bool TryNormalize(string package, out string normalised, out string warning, out string error)
        {
            normalised = null;
            warning = null;
            error = null;
            if (string.IsNullOrWhiteSpace(package))
            {
                error = "Package identifier cannot be empty.";
                return false;
            }
            if (IsUrl(package))
            {
                warning = "Installing from git URL. Ensure this is a trusted source — git packages execute code on import.";
                normalised = package;
                return true;
            }
            if (package.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                warning = "Installing from local path. Ensure this path contains trusted package code.";
                normalised = package;
                return true;
            }
            var at = package.IndexOf('@');
            normalised = at >= 0 ? package.Substring(0, at).ToLowerInvariant() + package.Substring(at) : package.ToLowerInvariant();
            if (ValidName.IsMatch(NameOf(normalised))) return true;
            normalised = null;
            error = $"'{package}' is not a valid package identifier. Expected format: com.company.package or com.company.package@version.";
            return false;
        }

        /// <summary>The package name without a version (`com.x.y@1.0` gives `com.x.y`); a URL or path is returned as is.</summary>
        public static string NameOf(string identifier)
        {
            if (string.IsNullOrEmpty(identifier)) return identifier;
            var at = identifier.IndexOf('@');
            return at > 0 ? identifier.Substring(0, at) : identifier;
        }

        public static bool IsSourceLocation(string identifier) =>
            IsUrl(identifier) || identifier.StartsWith("file:", StringComparison.OrdinalIgnoreCase);

        /// <summary>A remote source: one of the URL schemes the Package Manager clones from, or anything ending in `.git`.</summary>
        private static bool IsUrl(string package)
        {
            if (package.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) return true;
            var colon = package.IndexOf("://", StringComparison.Ordinal);
            return colon > 0 && Array.Exists(UrlSchemes, scheme => string.Equals(scheme, package.Substring(0, colon), StringComparison.OrdinalIgnoreCase));
        }
    }
}
