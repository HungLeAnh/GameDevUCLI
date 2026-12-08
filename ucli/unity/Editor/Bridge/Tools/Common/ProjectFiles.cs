using System.IO;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Where the project's files are on disk: its root folder, and the file or folder an asset path names.</summary>
    internal static class ProjectFiles
    {
        /// <summary>The folder that holds Assets/, Packages/ and ProjectSettings/.</summary>
        public static string Root => Path.GetDirectoryName(Application.dataPath);

        /// <summary>The file or folder a project-relative path (`Assets/...`) names, on disk; never the working directory's.</summary>
        public static string DiskPath(string assetPath) => Path.Combine(Root, assetPath);
    }
}
