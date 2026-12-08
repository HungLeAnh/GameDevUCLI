namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `go.*` and `comp.*` wire types.</summary>
    internal static class GameObjectTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.Register("go.find", GameObjectOps.Find, "searchMethod", "searchTerm", "includeInactive", "pageSize");
            table.Register("go.get", GameObjectOps.Get, "id", "instanceID");
            table.Register("go.components", GameObjectOps.Components, "id", "instanceID", "pageSize", "cursor", "includeProperties");
            table.Register("go.create", GameObjectOps.Create, "name", "parent", "primitiveType", "tag", "layer", "position", "rotation", "scale", "componentProperties");
            table.Register("go.modify", GameObjectOps.Modify, "target", "searchMethod", "name", "new_name", "parent", "setActive", "tag", "layer", "position", "rotation", "scale", "componentProperties");
            table.Register("go.delete", GameObjectOps.Delete, "target", "searchMethod");
            table.Register("go.duplicate", GameObjectOps.Duplicate, "target", "searchMethod", "new_name", "parent");
            table.Register("comp.add", ComponentOps.Add, "target", "componentType", "searchMethod", "properties");
            table.Register("comp.remove", ComponentOps.Remove, "target", "componentType", "searchMethod", "componentIndex");
            table.Register("comp.set", ComponentOps.Set, "target", "componentType", "searchMethod", "componentIndex", "properties");
        }
    }
}
