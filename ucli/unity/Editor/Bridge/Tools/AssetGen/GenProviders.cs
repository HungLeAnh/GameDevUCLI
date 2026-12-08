using System;
using System.Collections.Generic;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>One generation provider as `gen <family>-providers` lists it.</summary>
    internal sealed class GenProviderInfo
    {
        public GenProviderInfo(string id, string kind, params string[] capabilities)
        {
            Id = id;
            Kind = kind;
            Capabilities = capabilities;
        }

        public string Id { get; }

        /// <summary>image | audio | model | marketplace.</summary>
        public string Kind { get; }

        public IReadOnlyList<string> Capabilities { get; }
    }

    /// <summary>
    /// The providers `gen` knows, in the order the listings show them, and the one text a missing key produces. A key is
    /// looked up only for an id listed here (<see cref="IsKnown"/>), so no request can probe other credentials.
    /// </summary>
    internal static class GenProviders
    {
        public const string Image = "image";
        public const string Audio = "audio";
        public const string Model = "model";
        public const string Marketplace = "marketplace";

        /// <summary>Provider ids: one key each (fal's key serves image and audio).</summary>
        public static readonly string[] Ids = { "tripo", "meshy", "sketchfab", "fal", "openrouter" };

        /// <summary>Every provider entry, fal once per kind.</summary>
        public static readonly IReadOnlyList<GenProviderInfo> Catalog = new[]
        {
            new GenProviderInfo("tripo", Model, "text", "image"),
            new GenProviderInfo("meshy", Model, "text", "image"),
            new GenProviderInfo("sketchfab", Marketplace, "search", "import"),
            new GenProviderInfo("fal", Image, "text", "image"),
            new GenProviderInfo("openrouter", Image, "text", "image"),
            new GenProviderInfo("fal", Audio, "text", "music", "sfx"),
        };

        public static bool IsKnown(string providerId) => providerId != null && Array.IndexOf(Ids, providerId) >= 0;

        /// <summary>The providers of one kind, in catalog order.</summary>
        public static IReadOnlyList<GenProviderInfo> OfKind(string kind)
        {
            var list = new List<GenProviderInfo>();
            foreach (var info in Catalog)
            {
                if (info.Kind == kind) list.Add(info);
            }
            return list;
        }

        /// <summary>
        /// What a command needing a key says when none is found: the places ucli reads, never a value. The variables are
        /// read by the Editor process, so one set only in the shell that runs ucli is not seen.
        /// </summary>
        public static string MissingKeyMessage(string providerId)
        {
            var upper = (providerId ?? string.Empty).ToUpperInvariant();
            return $"gen {providerId} needs an API key (set UCLI_{upper}_API_KEY or MCPFORUNITY_{upper}_API_KEY in the Unity "
                   + "Editor's environment, not ucli's shell, and restart the Editor; "
                   + $"or store it in the OS credential store as {KeyStore.ServiceName}:{providerId})";
        }
    }
}
