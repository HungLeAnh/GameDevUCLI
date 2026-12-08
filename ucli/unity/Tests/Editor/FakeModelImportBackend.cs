using System.Collections.Generic;
using System.IO;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// A model-import backend over a temp folder outside any project: `Assets/...` maps below <see cref="Root"/>, imports
    /// are recorded, every imported path gets a made-up GUID (unless <see cref="Unregistered"/> is set).
    /// </summary>
    internal sealed class FakeModelImportBackend : IModelImportBackend
    {
        public FakeModelImportBackend(string root)
        {
            Root = root;
        }

        public string Root { get; }

        public bool GltfAvailable { get; set; }

        public bool Unregistered { get; set; }

        public List<string> Folders { get; } = new List<string>();

        public List<string> Imports { get; } = new List<string>();

        public List<(string path, string animationType, float targetSize)> Settings { get; } = new List<(string, string, float)>();

        public List<(string path, bool asSprite, bool transparent)> ImageSettings { get; } = new List<(string, bool, bool)>();

        public List<string> AudioSettings { get; } = new List<string>();

        public string ToAbsolute(string projectPath) => Path.GetFullPath(Path.Combine(Root, projectPath));

        public void EnsureFolder(string projectFolder)
        {
            Folders.Add(projectFolder);
            Directory.CreateDirectory(ToAbsolute(projectFolder));
        }

        public void Import(string projectPath, bool recursive) => Imports.Add(projectPath + (recursive ? " (recursive)" : ""));

        public string GuidOf(string projectPath) => Unregistered ? "" : "guid-" + projectPath.GetHashCode().ToString("x8");

        public bool CanImportGltf() => GltfAvailable;

        public void ApplyModelSettings(string projectPath, string animationType, float targetSize) =>
            Settings.Add((projectPath, animationType, targetSize));

        public void ApplyImageSettings(string projectPath, bool asSprite, bool transparent) =>
            ImageSettings.Add((projectPath, asSprite, transparent));

        public void ApplyAudioSettings(string projectPath) => AudioSettings.Add(projectPath);
    }
}
