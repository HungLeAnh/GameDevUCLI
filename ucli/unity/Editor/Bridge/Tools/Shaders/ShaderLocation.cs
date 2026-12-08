using System.IO;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Where a named shader file lives: its folder under Assets/, its asset path and the file on disk.</summary>
    internal sealed class ShaderLocation
    {
        public ShaderLocation(string name, string folder)
        {
            Name = name;
            Folder = folder;
            AssetPath = $"{folder}/{name}.shader";
            DiskPath = ProjectFiles.DiskPath(AssetPath);
        }

        public string Name { get; }

        /// <summary>`Assets/...` without a trailing slash.</summary>
        public string Folder { get; }

        public string AssetPath { get; }

        public string DiskPath { get; }
    }
}
