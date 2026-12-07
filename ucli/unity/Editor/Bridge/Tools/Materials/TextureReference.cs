using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>A texture named by an instruction `{"find": "<asset path or name>"}`.</summary>
    internal static class TextureReference
    {
        /// <summary>True with the texture when <paramref name="reference"/> has a `find` that names one (an asset path, else the first asset of that name).</summary>
        public static bool TryResolve(JObject reference, out Texture texture)
        {
            texture = null;
            var find = reference["find"]?.ToString();
            if (string.IsNullOrWhiteSpace(find)) return false;
            if (AssetPaths.TryNormalize(find, out var path)) texture = AssetDatabase.LoadAssetAtPath<Texture>(path);
            if (texture != null) return true;
            foreach (var guid in AssetDatabase.FindAssets($"t:Texture {find}"))
            {
                texture = AssetDatabase.LoadAssetAtPath<Texture>(AssetDatabase.GUIDToAssetPath(guid));
                if (texture != null) return true;
            }
            return false;
        }
    }
}
