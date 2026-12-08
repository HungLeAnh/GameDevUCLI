using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The Editor-state and Editor-control wire types: status, editor.*, menu.*, tag.*, layer.*, close.</summary>
    internal static class EditorTools
    {
        public const string Status = "status";

        public static void Register(BridgeToolTable table)
        {
            table.Register(Status, StatusOps.Status);
            var playMode = new UnityPlayModeControl();
            table.Register("editor.state", EditorControlOps.State);
            table.Register("editor.play", p => EditorControlOps.Play(playMode));
            table.Register("editor.pause", p => EditorControlOps.Pause(playMode));
            table.Register("editor.stop", p => EditorControlOps.Stop(playMode));
            table.Register("editor.undo", EditorControlOps.Undo);
            table.Register("editor.redo", EditorControlOps.Redo);
            table.Register("editor.tool", EditorControlOps.Tool, "toolName");
            table.Register("editor.selection", EditorControlOps.Selection);
            table.Register("editor.windows", EditorControlOps.Windows);
            table.Register("menu.list", MenuOps.List, "search", "refresh");
            table.Register("menu.run", p => MenuOps.Run(p, EditorApplication.ExecuteMenuItem), "menu_path");
            table.Register("tag.list", TagLayerOps.TagList);
            table.Register("tag.add", TagLayerOps.TagAdd, "tagName");
            table.Register("tag.remove", TagLayerOps.TagRemove, "tagName");
            table.Register("layer.list", TagLayerOps.LayerList);
            table.Register("layer.add", TagLayerOps.LayerAdd, "layerName");
            table.Register("layer.remove", TagLayerOps.LayerRemove, "layerName");
            table.Register(CloseOps.WireType, CloseOps.Run);
        }
    }
}
