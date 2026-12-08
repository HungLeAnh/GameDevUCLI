using System.Collections.Generic;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>One installed or searched package, as the package commands show it.</summary>
    internal sealed class PackageSummary
    {
        public string Name { get; set; }
        public string PackageId { get; set; }
        public string Version { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string Source { get; set; }
        public string ResolvedPath { get; set; }
        public string Author { get; set; }
        public List<KeyValuePair<string, string>> Dependencies { get; } = new List<KeyValuePair<string, string>>();
    }
}
