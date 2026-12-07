namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Where a build job is: scheduled, running, or one of the ends.</summary>
    internal enum BuildJobState
    {
        Pending,
        Building,
        Succeeded,
        Failed,
        Cancelled,
        Skipped,
    }
}
