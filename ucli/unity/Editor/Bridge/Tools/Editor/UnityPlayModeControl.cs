using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The real Editor's play mode.</summary>
    internal sealed class UnityPlayModeControl : IPlayModeControl
    {
        public bool IsPlaying
        {
            get => EditorApplication.isPlaying;
            set => EditorApplication.isPlaying = value;
        }

        public bool IsPaused
        {
            get => EditorApplication.isPaused;
            set => EditorApplication.isPaused = value;
        }
    }
}
