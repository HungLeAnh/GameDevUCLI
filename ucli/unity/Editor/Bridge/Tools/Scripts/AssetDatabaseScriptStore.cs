using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The Editor's <see cref="IScriptStore"/>: the asset database, whose import of a .cs starts a compile.</summary>
    internal sealed class AssetDatabaseScriptStore : IScriptStore
    {
        public void EnsureFolder(string assetFolder) => AssetPaths.EnsureFolder(assetFolder);

        public void Imported(string assetPath) => AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);

        public bool Trash(string assetPath) => AssetDatabase.MoveAssetToTrash(assetPath);
    }
}
