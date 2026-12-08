namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `uitk.*` wire types.</summary>
    internal static class UiToolkitTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.Register("uitk.create", UiFileOps.Create, "path", "contents", "contents_encoded", "encoded_contents");
            table.Register("uitk.read", UiFileOps.Read, "path");
            table.Register("uitk.update", UiFileOps.Update, "path", "contents", "contents_encoded", "encoded_contents");
            table.Register("uitk.delete", UiFileOps.Delete, "path");
            table.Register("uitk.list", UiFileOps.List, "path", "filter_type", "page_size", "page_number");
            table.Register("uitk.attach-ui-document", UiDocumentOps.Attach, "target", "source_asset", "panel_settings", "sort_order");
            table.Register("uitk.detach-ui-document", UiDocumentOps.Detach, "target");
            table.Register("uitk.create-panel-settings", PanelSettingsOps.Create, "path", "scale_mode", "reference_resolution", "settings");
            table.Register("uitk.update-panel-settings", PanelSettingsOps.Update, "path", "settings");
            table.Register("uitk.get-visual-tree", UiDocumentOps.VisualTree, "target", "max_depth");
            table.Register("uitk.render-ui", UiRenderer.Render, "target", "path", "width", "height", "include_image", "file_name", "output_folder");
            table.Register("uitk.link-stylesheet", UiFileOps.LinkStylesheet, "path", "stylesheet");
            table.Register("uitk.modify-visual-element", UiDocumentOps.Modify, "target", "element_name", "text", "tooltip", "add_classes", "remove_classes", "toggle_classes", "enabled", "visible", "style", "inline_style");
        }
    }
}
