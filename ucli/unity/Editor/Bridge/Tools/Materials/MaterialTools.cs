namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `mat.*` wire types.</summary>
    internal static class MaterialTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.Register("mat.create", MaterialOps.Create, "materialPath", "shader", "color", "property", "properties");
            table.Register("mat.set-material-shader-property", MaterialOps.SetShaderProperty, "materialPath", "property", "value");
            table.Register("mat.set-material-color", MaterialOps.SetColor, "materialPath", "color", "property");
            table.Register("mat.color", MaterialOps.SetColor, "materialPath", "color", "property");
            table.Register("mat.assign-material-to-renderer", MaterialOps.AssignToRenderer, "target", "materialPath", "searchMethod", "slot");
            table.Register("mat.set-renderer-color", MaterialOps.SetRendererColor, "target", "color", "searchMethod", "slot", "mode");
            table.Register("mat.get-material-info", MaterialOps.Info, "materialPath");
        }
    }
}
