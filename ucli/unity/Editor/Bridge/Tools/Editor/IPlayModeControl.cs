namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The Editor's play and pause state, behind a seam so tests do not change the real mode.</summary>
    internal interface IPlayModeControl
    {
        bool IsPlaying { get; set; }

        bool IsPaused { get; set; }
    }
}
