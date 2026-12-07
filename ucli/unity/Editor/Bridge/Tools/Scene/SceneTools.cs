namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `scene.*` wire types (`scene.hierarchy` is the read `scene tree` is built from).</summary>
    internal static class SceneTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.Register("scene.active", SceneOps.Active);
            table.Register("scene.list", SceneOps.List);
            table.Register("scene.build", SceneOps.Build);
            table.Register("scene.load", SceneOps.Load, "path", "name", "buildIndex", "additive");
            table.Register("scene.save", SceneOps.Save, "path");
            table.Register("scene.create", SceneOps.Create, "name", "path");
            table.Register("scene.hierarchy", SceneOps.Hierarchy, "root", "depth", "pageSize");
        }
    }
}
