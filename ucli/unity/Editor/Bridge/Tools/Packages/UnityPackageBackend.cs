using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor.PackageManager;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The real Package Manager.</summary>
    internal sealed class UnityPackageBackend : IPackageBackend
    {
        public string ManifestPath => Path.Combine(Application.dataPath, "..", "Packages", "manifest.json");

        public IPackageRequest Add(string identifier) => new UnityPackageRequest(Client.Add(identifier));

        public IPackageRequest Remove(string name) => new UnityPackageRequest(Client.Remove(name));

        public IPackageRequest Embed(string name) => new UnityPackageRequest(Client.Embed(name));

        public IPackageRequest List() => new UnityPackageRequest(Client.List());

        public IPackageRequest Search(string query) => new UnityPackageRequest(Client.Search(query));

        public void Resolve() => Client.Resolve();

        public IReadOnlyList<PackageSummary> Registered() => PackageInfo.GetAllRegisteredPackages().Select(Summarise).ToList();

        public static PackageSummary Summarise(PackageInfo info)
        {
            var summary = new PackageSummary
            {
                Name = info.name,
                PackageId = info.packageId,
                Version = info.version,
                DisplayName = info.displayName,
                Description = info.description,
                Source = info.source.ToString(),
                ResolvedPath = info.resolvedPath,
                Author = info.author?.name,
            };
            foreach (var dependency in info.dependencies) summary.Dependencies.Add(new KeyValuePair<string, string>(dependency.name, dependency.version));
            return summary;
        }
    }
}
