namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>A provider-side task's state as one poll reports it, the same for every provider.</summary>
    internal enum GenRemoteState
    {
        Queued,
        Running,
        Succeeded,
        Failed,
    }
}
