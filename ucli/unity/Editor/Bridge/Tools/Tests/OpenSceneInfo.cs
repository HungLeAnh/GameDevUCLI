namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>What a test run needs to know about an open scene: its file (empty when untitled) and whether it has unsaved changes.</summary>
    internal readonly struct OpenSceneInfo
    {
        public OpenSceneInfo(string path, bool isDirty)
        {
            Path = path ?? "";
            IsDirty = isDirty;
        }

        public string Path { get; }

        public bool IsDirty { get; }
    }
}
