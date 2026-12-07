namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>An add, remove or embed the Package Manager is working on (or finished).</summary>
    internal sealed class PackageJob
    {
        public const string Running = "running";
        public const string Succeeded = "succeeded";
        public const string Failed = "failed";

        public string JobId { get; set; }
        public string Status { get; set; } = Running;
        public string Operation { get; set; }
        public string Package { get; set; }
        public long StartedUnixMs { get; set; }
        public long? FinishedUnixMs { get; set; }
        public long LastUpdateUnixMs { get; set; }
        public string Error { get; set; }
        public string ResultVersion { get; set; }
        public string ResultName { get; set; }
    }
}
