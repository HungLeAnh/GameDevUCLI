namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The `asset.*` wire types written for the bridge. `asset.deps`, `asset.refs` and `asset.components` are older tools
    /// and stay with <see cref="UcliOwnTools"/>.
    /// </summary>
    internal static class AssetTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.Register("asset.search", AssetOps.Search, "searchPattern", "filterType", "path", "pageNumber", "pageSize");
            table.Register("asset.info", AssetOps.Info, "path", "generatePreview");
            table.Register("asset.create", AssetOps.Create, "path", "assetType", "properties");
            table.Register("asset.modify", AssetOps.Modify, "path", "properties");
            table.Register("asset.folder", AssetOps.Folder, "path");
            table.Register("asset.import", AssetOps.Import, "path");
            table.Register("asset.delete", AssetOps.Delete, "path");
            table.Register("asset.move", AssetOps.Move, "path", "destination");
            table.Register("asset.duplicate", AssetOps.Duplicate, "path", "destination");
        }
    }
}
