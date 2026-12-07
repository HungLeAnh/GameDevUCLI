using System.Collections.Generic;
using System.IO;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>A Package Manager that only records what it was asked, with a manifest file in a temp folder.</summary>
    internal sealed class FakePackageBackend : IPackageBackend
    {
        public FakePackageBackend()
        {
            var folder = Path.Combine(Path.GetTempPath(), "ucli-pkg-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            ManifestPath = Path.Combine(folder, "manifest.json");
        }

        public string ManifestPath { get; }
        public List<PackageSummary> Installed { get; } = new List<PackageSummary>();
        public List<string> Calls { get; } = new List<string>();
        public FakePackageRequest Next { get; set; } = new FakePackageRequest();
        public int Resolves { get; private set; }

        public IPackageRequest Add(string identifier) => Record("add " + identifier);
        public IPackageRequest Remove(string name) => Record("remove " + name);
        public IPackageRequest Embed(string name) => Record("embed " + name);
        public IPackageRequest List() => Record("list");
        public IPackageRequest Search(string query) => Record("search " + query);
        public void Resolve() => Resolves++;
        public IReadOnlyList<PackageSummary> Registered() => Installed;

        public void Dispose() => Directory.Delete(Path.GetDirectoryName(ManifestPath), true);

        private IPackageRequest Record(string call)
        {
            Calls.Add(call);
            return Next;
        }
    }
}
