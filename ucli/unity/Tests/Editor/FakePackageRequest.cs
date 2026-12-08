using System.Collections.Generic;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>A Package Manager request a test finishes by hand.</summary>
    internal sealed class FakePackageRequest : IPackageRequest
    {
        public bool IsCompleted { get; set; }
        public string Error { get; set; }
        public string ResultName { get; set; }
        public string ResultVersion { get; set; }
        public IReadOnlyList<PackageSummary> Items { get; set; } = new List<PackageSummary>();
    }
}
