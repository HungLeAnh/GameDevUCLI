using System.Collections.Generic;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The Package Manager as the package commands use it: a seam, so tests never touch a real project's manifest.</summary>
    internal interface IPackageBackend
    {
        /// <summary>Full path of the project's Packages/manifest.json.</summary>
        string ManifestPath { get; }

        IPackageRequest Add(string identifier);
        IPackageRequest Remove(string name);
        IPackageRequest Embed(string name);
        IPackageRequest List();
        IPackageRequest Search(string query);

        /// <summary>Starts a resolve of the manifest.</summary>
        void Resolve();

        /// <summary>Every registered package (the packages the project has installed, direct and indirect).</summary>
        IReadOnlyList<PackageSummary> Registered();
    }
}
