using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The outcome of placing and importing a model: its asset path and GUID, or an error.</summary>
    internal sealed class GenImportResult
    {
        public string AssetPath;
        public string AssetGuid;
        public string Error;

        public bool IsSuccess => Error == null;

        public static GenImportResult Fail(string error) => new GenImportResult { Error = error };
    }

    /// <summary>
    /// Puts a model into the project and imports it: a file copied (local import) or bytes written (a download) under an
    /// Assets/ folder, then imported. A .zip is unpacked next to itself (<see cref="SafeZipExtractor"/>) and its first model
    /// imported (.fbx/.obj before .glb/.gltf). FBX/OBJ get the rig type and the target size; glTF needs glTFast, checked
    /// before anything is written.
    /// </summary>
    internal sealed class GenModelImporter
    {
        public static readonly string[] SupportedExtensions = { ".fbx", ".obj", ".glb", ".gltf", ".zip" };
        public const string GltfastMissing = "importing .glb/.gltf needs the glTFast package (com.unity.cloud.gltfast); use .fbx or .obj, or install it";

        private static readonly Dictionary<string, ModelImporterAnimationType> Rigs = new Dictionary<string, ModelImporterAnimationType>
        {
            ["humanoid"] = ModelImporterAnimationType.Human,
            ["human"] = ModelImporterAnimationType.Human,
            ["generic"] = ModelImporterAnimationType.Generic,
            ["legacy"] = ModelImporterAnimationType.Legacy,
        };

        private readonly IModelImportBackend _backend;

        public GenModelImporter(IModelImportBackend backend)
        {
            _backend = backend;
        }

        public static bool IsSupported(string extension) =>
            Array.IndexOf(SupportedExtensions, (extension ?? string.Empty).ToLowerInvariant()) >= 0;

        /// <summary>The rig for an `animation_type` word; no rig for anything it does not name.</summary>
        public static ModelImporterAnimationType RigOf(string animationType) =>
            Rigs.TryGetValue((animationType ?? string.Empty).Trim().ToLowerInvariant(), out var rig) ? rig : ModelImporterAnimationType.None;

        /// <summary>Copies <paramref name="sourceAbsolute"/> into <paramref name="folder"/> as a free `stem.ext` and imports it.</summary>
        public GenImportResult ImportCopy(string sourceAbsolute, string folder, string stem, string animationType, float targetSize)
        {
            var extension = Path.GetExtension(sourceAbsolute).ToLowerInvariant();
            if (IsGltf(extension) && !_backend.CanImportGltf()) return GenImportResult.Fail(GltfastMissing);
            var projectPath = Place(folder, stem, extension, absolute => File.Copy(sourceAbsolute, absolute));
            return Import(projectPath, animationType, targetSize);
        }

        /// <summary>Writes downloaded <paramref name="bytes"/> into <paramref name="folder"/> as a free `stem.ext` and imports it.</summary>
        public GenImportResult ImportBytes(byte[] bytes, string folder, string stem, string extension, string animationType, float targetSize)
        {
            var ext = "." + (extension ?? string.Empty).TrimStart('.').ToLowerInvariant();
            if (!IsSupported(ext)) return GenImportResult.Fail($"unsupported model type '{ext}'");
            if (IsGltf(ext) && !_backend.CanImportGltf()) return GenImportResult.Fail(GltfastMissing);
            var projectPath = Place(folder, stem, ext, absolute => File.WriteAllBytes(absolute, bytes));
            return Import(projectPath, animationType, targetSize);
        }

        /// <summary>Imports a model file already under Assets/ (a .zip is unpacked first).</summary>
        public GenImportResult Import(string projectPath, string animationType, float targetSize)
        {
            var extension = Path.GetExtension(projectPath).ToLowerInvariant();
            var modelPath = projectPath;
            if (extension == ".zip")
            {
                modelPath = Unpack(projectPath, out var error);
                if (modelPath == null) return GenImportResult.Fail(error);
                extension = Path.GetExtension(modelPath).ToLowerInvariant();
                if (IsGltf(extension) && !_backend.CanImportGltf()) return GenImportResult.Fail(GltfastMissing);
            }
            _backend.Import(modelPath, false);
            if (!IsGltf(extension)) _backend.ApplyModelSettings(modelPath, animationType, targetSize);
            var guid = _backend.GuidOf(modelPath);
            if (string.IsNullOrEmpty(guid)) return GenImportResult.Fail($"Unity did not import '{modelPath}' as an asset");
            return new GenImportResult { AssetPath = modelPath, AssetGuid = guid };
        }

        private string Place(string folder, string stem, string extension, Action<string> write)
        {
            _backend.EnsureFolder(folder);
            var projectPath = GenOutputPaths.UniqueFile(folder, stem, extension, path => File.Exists(_backend.ToAbsolute(path)));
            write(_backend.ToAbsolute(projectPath));
            return projectPath;
        }

        /// <summary>Unpacks `x.zip` into the folder `x` and returns the model to import, or null with an error.</summary>
        private string Unpack(string zipProjectPath, out string error)
        {
            error = null;
            var folder = zipProjectPath.Substring(0, zipProjectPath.Length - ".zip".Length);
            _backend.EnsureFolder(folder);
            var written = SafeZipExtractor.ExtractTo(_backend.ToAbsolute(zipProjectPath), _backend.ToAbsolute(folder));
            _backend.Import(folder, true);
            string gltf = null;
            foreach (var absolute in written)
            {
                var extension = Path.GetExtension(absolute).ToLowerInvariant();
                var projectPath = folder + "/" + absolute.Substring(_backend.ToAbsolute(folder).Length).TrimStart('\\', '/').Replace('\\', '/');
                if (extension == ".fbx" || extension == ".obj") return projectPath;
                if (gltf == null && IsGltf(extension)) gltf = projectPath;
            }
            if (gltf == null) error = "the archive holds no model file (.fbx, .obj, .glb or .gltf)";
            return gltf;
        }

        private static bool IsGltf(string extension) => extension == ".glb" || extension == ".gltf";
    }
}
