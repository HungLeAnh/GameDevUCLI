using System;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Finds a material, texture or mesh a vfx command names by asset path or by name.</summary>
    internal static class VfxAssets
    {
        private const string SubAssetSeparator = "::";

        /// <summary>
        /// The asset at this path (`Assets/` implied), else the first asset of type <typeparamref name="T"/> with this name.
        /// `path::Name` picks the sub-asset called Name inside the file, which is how a built-in mesh is named
        /// (`Library/unity default resources::Cube`). Null when nothing matches.
        /// </summary>
        public static T Find<T>(string pathOrName) where T : UnityEngine.Object
        {
            if (string.IsNullOrWhiteSpace(pathOrName)) return null;
            var separator = pathOrName.IndexOf(SubAssetSeparator, StringComparison.Ordinal);
            if (separator > 0) return FindSubAsset<T>(pathOrName.Substring(0, separator), pathOrName.Substring(separator + SubAssetSeparator.Length));

            if (AssetPaths.TryNormalize(pathOrName, out var path))
            {
                var direct = AssetDatabase.LoadAssetAtPath<T>(path);
                if (direct != null) return direct;
            }
            foreach (var guid in AssetDatabase.FindAssets($"t:{typeof(T).Name} {pathOrName}"))
            {
                var found = AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid));
                if (found != null) return found;
            }
            return null;
        }

        private static T FindSubAsset<T>(string file, string name) where T : UnityEngine.Object
        {
            var path = file.StartsWith("Library/", StringComparison.OrdinalIgnoreCase) ? file : AssetPaths.TryNormalize(file, out var normal) ? normal : file;
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is T typed && asset.name == name) return typed;
            }
            return null;
        }
    }
}
