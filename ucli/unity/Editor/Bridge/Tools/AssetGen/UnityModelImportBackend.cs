using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary><see cref="IModelImportBackend"/> on the AssetDatabase and Unity's Model/Texture/Audio importers.</summary>
    internal sealed class UnityModelImportBackend : IModelImportBackend
    {
        private const string GltfastType = "GLTFast.GltfImport";

        public string ToAbsolute(string projectPath) =>
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? string.Empty, projectPath));

        public void EnsureFolder(string projectFolder) => AssetPaths.EnsureFolder(projectFolder);

        public void Import(string projectPath, bool recursive) =>
            AssetDatabase.ImportAsset(projectPath, recursive
                ? ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate
                : ImportAssetOptions.ForceUpdate);

        public string GuidOf(string projectPath) => AssetDatabase.AssetPathToGUID(projectPath);

        public bool CanImportGltf()
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (assembly.GetType(GltfastType, false) != null) return true;
                }
                catch (Exception)
                {
                    // a dynamic or broken assembly: not glTFast
                }
            }
            return false;
        }

        public void ApplyModelSettings(string projectPath, string animationType, float targetSize)
        {
            if (!(AssetImporter.GetAtPath(projectPath) is ModelImporter importer)) return;
            importer.useFileScale = true;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.animationType = GenModelImporter.RigOf(animationType);
            var factor = ResizeFactor(LargestSide(projectPath), targetSize);
            if (factor.HasValue)
            {
                // The file's own unit no longer applies once the model is resized to the asked size.
                importer.useFileScale = false;
                importer.globalScale = Mathf.Clamp(importer.globalScale * factor.Value, 0.0001f, 1000000f);
            }
            importer.SaveAndReimport();
        }

        /// <summary>The scale that brings the largest side to the target size; null when no target, no size, or within 1%.</summary>
        private static float? ResizeFactor(float largestSide, float targetSize)
        {
            if (targetSize <= 0f || largestSide <= 0.0001f) return null;
            var factor = targetSize / largestSide;
            return Math.Abs(factor - 1f) > 0.01f ? factor : (float?)null;
        }

        public void ApplyImageSettings(string projectPath, bool asSprite, bool transparent)
        {
            if (!(AssetImporter.GetAtPath(projectPath) is TextureImporter importer)) return;
            importer.textureType = asSprite ? TextureImporterType.Sprite : TextureImporterType.Default;
            importer.alphaIsTransparency = transparent;
            importer.sRGBTexture = true;
            if (asSprite)
            {
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.mipmapEnabled = false;
            }
            importer.SaveAndReimport();
        }

        public void ApplyAudioSettings(string projectPath)
        {
            if (!(AssetImporter.GetAtPath(projectPath) is AudioImporter importer)) return;
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(projectPath);
            var length = clip != null ? clip.length : 0f;
            var settings = importer.defaultSampleSettings;
            if (length > 30f) settings.loadType = AudioClipLoadType.Streaming;
            else if (length > 10f) settings.loadType = AudioClipLoadType.CompressedInMemory;
            else settings.loadType = AudioClipLoadType.DecompressOnLoad;
            importer.defaultSampleSettings = settings;
            importer.forceToMono = false;
            importer.loadInBackground = false;
            importer.SaveAndReimport();
        }

        private static float LargestSide(string projectPath)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(projectPath);
            if (root == null) return 0f;
            var any = false;
            var bounds = new Bounds();
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true)) Grow(filter.sharedMesh, ref bounds, ref any);
            foreach (var skinned in root.GetComponentsInChildren<SkinnedMeshRenderer>(true)) Grow(skinned.sharedMesh, ref bounds, ref any);
            return any ? Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z)) : 0f;
        }

        private static void Grow(Mesh mesh, ref Bounds bounds, ref bool any)
        {
            if (mesh == null) return;
            if (any) bounds.Encapsulate(mesh.bounds);
            else bounds = mesh.bounds;
            any = true;
        }
    }
}
