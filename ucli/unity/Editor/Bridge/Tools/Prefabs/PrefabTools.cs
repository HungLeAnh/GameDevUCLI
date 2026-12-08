namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The `prefab.*` wire types written for the bridge. `prefab.hierarchy`, `.overrides`, `.apply` and `.revert` are older
    /// tools and stay with <see cref="UcliOwnTools"/>.
    /// </summary>
    internal static class PrefabTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.Register("prefab.info", PrefabStageOps.Info, "prefabPath");
            table.Register("prefab.create", PrefabStageOps.Create, "target", "prefabPath", "allowOverwrite", "unlinkIfInstance", "searchInactive");
            table.Register("prefab.open", PrefabStageOps.Open, "prefabPath");
            table.Register("prefab.save", PrefabStageOps.Save);
            table.Register("prefab.close", PrefabStageOps.Close, "saveBeforeClose");
            table.Register("prefab.stage", PrefabStageOps.Stage);
        }
    }
}
