namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `so.*` wire types.</summary>
    internal static class ScriptableObjectTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.Register("so.create", ScriptableObjectOps.Create, "typeName", "folderPath", "assetName", "overwrite", "patches");
            table.Register("so.modify", ScriptableObjectOps.Modify, "target", "patches", "dryRun");
        }
    }
}
