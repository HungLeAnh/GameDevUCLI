namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>What `refresh` asks of the Editor (a seam: tests record the calls instead of refreshing).</summary>
    internal interface IRefreshEditor
    {
        bool IsCompiling { get; }

        bool IsUpdating { get; }

        bool TestsRunning { get; }

        void Refresh(bool force);

        void RequestScriptCompilation();
    }
}
