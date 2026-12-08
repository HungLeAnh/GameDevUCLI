namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The Editor calls a model import makes, behind a seam: production is <see cref="UnityModelImportBackend"/>
    /// (AssetDatabase + ModelImporter); tests count the calls or use the real one on a scratch folder.
    /// </summary>
    internal interface IModelImportBackend
    {
        /// <summary>An absolute path for a project path (`Assets/...`).</summary>
        string ToAbsolute(string projectPath);

        /// <summary>Makes every missing folder of an Assets/ path (each gets its .meta).</summary>
        void EnsureFolder(string projectFolder);

        /// <summary>Imports one file, or a folder and everything in it.</summary>
        void Import(string projectPath, bool recursive);

        /// <summary>The asset's GUID; empty when Unity did not register it.</summary>
        string GuidOf(string projectPath);

        /// <summary>True when glTFast (needed for .glb/.gltf) is loaded.</summary>
        bool CanImportGltf();

        /// <summary>FBX/OBJ settings: rig type (none|generic|humanoid|legacy) and, when the model's size is known, a
        /// scale so its largest side is <paramref name="targetSize"/> units.</summary>
        void ApplyModelSettings(string projectPath, string animationType, float targetSize);
    }
}
