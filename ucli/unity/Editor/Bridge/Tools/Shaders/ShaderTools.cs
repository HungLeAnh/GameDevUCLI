namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `shader.*` wire types.</summary>
    internal static class ShaderTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.Register("shader.create", ShaderOps.Create, "name", "path", "contents", "contentsEncoded", "encodedContents");
            table.Register("shader.read", ShaderOps.Read, "name", "path");
            table.Register("shader.update", ShaderOps.Update, "name", "path", "contents", "contentsEncoded", "encodedContents");
            table.Register("shader.delete", ShaderOps.Delete, "name", "path");
        }
    }
}
