using UnityEditor;
using UnityEngine;

namespace Ucli.Editor
{
    /// <summary>Gives UcliPath its Editor-only asset loader.</summary>
    [InitializeOnLoad]
    public static class UcliToolsBootstrap
    {
        static UcliToolsBootstrap()
        {
            UcliPath.AssetResolver = LoadAsset;
        }

        private static Object LoadAsset(string assetPath) => AssetDatabase.LoadAssetAtPath<Object>(assetPath);
    }
}
