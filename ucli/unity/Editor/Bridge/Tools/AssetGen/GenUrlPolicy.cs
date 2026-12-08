using System;
using System.Collections.Generic;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// What `gen` lets a provider response steer: a key is only ever sent over https to the provider's own host, and a
    /// result file is fetched only over https (without the key) and written only with an extension allowed for its
    /// kind. Provider responses are untrusted: a `.cs` or `.asmdef` landing under Assets/ would run code in the Editor.
    /// </summary>
    internal static class GenUrlPolicy
    {
        private static readonly HashSet<string> ImageExtensions = Set("png", "jpg", "jpeg", "webp", "tga", "exr", "gif", "bmp", "tif", "tiff", "psd");
        private static readonly HashSet<string> AudioExtensions = Set("wav", "mp3", "ogg", "aif", "aiff", "flac");
        private static readonly HashSet<string> ModelExtensions = Set("glb", "gltf", "fbx", "obj", "zip");
        private static readonly HashSet<string> NoExtensions = Set();

        /// <summary>Null when a request carrying a key may go to <paramref name="url"/>; otherwise why not (the URL is not echoed).</summary>
        public static string CheckCredentialedUrl(string url, string providerHost)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                return $"refusing to send a key to a non-https URL (expected https://{providerHost})";
            if (!string.Equals(uri.Host, providerHost, StringComparison.OrdinalIgnoreCase))
                return $"refusing to send a key to host '{uri.Host}' (expected {providerHost})";
            return null;
        }

        /// <summary>Null when a result file may be fetched from <paramref name="url"/> (https only).</summary>
        public static string CheckDownloadUrl(string url)
        {
            return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
                ? null
                : "refusing to download a result from a non-https URL";
        }

        /// <summary>True when a result of <paramref name="kind"/> may be written with <paramref name="extension"/> (with or without the dot).</summary>
        public static bool IsAllowedResultExtension(string kind, string extension) =>
            ExtensionsFor(kind).Contains((extension ?? string.Empty).TrimStart('.'));

        private static HashSet<string> ExtensionsFor(string kind)
        {
            switch (kind)
            {
                case GenProviders.Image: return ImageExtensions;
                case GenProviders.Audio: return AudioExtensions;
                case GenProviders.Model:
                case GenProviders.Marketplace: return ModelExtensions;
                default: return NoExtensions; // an unexpected kind allows nothing
            }
        }

        private static HashSet<string> Set(params string[] items) => new HashSet<string>(items, StringComparer.OrdinalIgnoreCase);
    }
}
