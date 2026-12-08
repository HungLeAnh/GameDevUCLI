namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Every wire type the Editor's bridge serves: each area registers its own.</summary>
    internal static class ToolCatalog
    {
        public static BridgeToolTable Build()
        {
            var table = new BridgeToolTable();
            EditorTools.Register(table);
            SceneTools.Register(table);
            GameObjectTools.Register(table);
            AssetTools.Register(table);
            ScriptTools.Register(table);
            PrefabTools.Register(table);
            MaterialTools.Register(table);
            ShaderTools.Register(table);
            TextureTools.Register(table);
            ScriptableObjectTools.Register(table);
            UiToolkitTools.Register(table);
            PackageTools.Register(table);
            BuildTools.Register(table);
            AnimationTools.Register(table);
            CameraTools.Register(table);
            GraphicsTools.Register(table);
            ProfilerTools.Register(table);
            VfxTools.Register(table);
            ProBuilderTools.Register(table);
            PhysicsTools.Register(table);
            GenTools.Register(table);
            UcliOwnTools.Register(table);
            ExecTools.Register(table);
            RefreshTools.Register(table);
            TestTools.Register(table);
            BatchTool.Register(table);
            BridgeManifest.Register(table);
            return table;
        }
    }
}
