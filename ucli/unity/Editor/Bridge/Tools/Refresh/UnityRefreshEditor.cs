using UnityEditor;
using UnityEditor.Compilation;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The Editor itself behind <see cref="IRefreshEditor"/>.</summary>
    internal sealed class UnityRefreshEditor : IRefreshEditor
    {
        public static UnityRefreshEditor Instance { get; } = new UnityRefreshEditor();

        public bool IsCompiling => EditorApplication.isCompiling;

        public bool IsUpdating => EditorApplication.isUpdating;

        public bool TestsRunning => TestJobStore.Editor.IsRunning;

        /// <summary>Synchronous, so the answer describes the Editor after the import; `force` also re-checks unchanged assets.</summary>
        public void Refresh(bool force) =>
            AssetDatabase.Refresh(force
                ? ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport
                : ImportAssetOptions.ForceSynchronousImport);

        public void RequestScriptCompilation() => CompilationPipeline.RequestScriptCompilation();
    }
}
