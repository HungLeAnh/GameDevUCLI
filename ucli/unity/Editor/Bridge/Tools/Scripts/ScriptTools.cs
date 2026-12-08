namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `script.*` wire types.</summary>
    internal static class ScriptTools
    {
        public static void Register(BridgeToolTable table)
        {
            var ops = ScriptOps.ForEditor();
            table.Register("script.read", ops.Read, "name", "path");
            table.Register("script.create", ops.Create, "name", "path", "contents", "scriptType", "namespace");
            table.Register("script.validate", ops.Validate, "name", "path", "level");
            table.Register("script.sha", ops.Sha, "name", "path");
            table.Register("script.delete", ops.Delete, "name", "path");
        }
    }
}
