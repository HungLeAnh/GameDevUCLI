using System.Collections.Generic;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>A started Package Manager request: finished or not, its failure text, and what it produced.</summary>
    internal interface IPackageRequest
    {
        bool IsCompleted { get; }

        /// <summary>Null on success; the Package Manager's text (or "Unknown package manager error") when the request failed.</summary>
        string Error { get; }

        /// <summary>The name and version an add or embed installed.</summary>
        string ResultName { get; }

        string ResultVersion { get; }

        /// <summary>The packages a list or search found.</summary>
        IReadOnlyList<PackageSummary> Items { get; }
    }
}
