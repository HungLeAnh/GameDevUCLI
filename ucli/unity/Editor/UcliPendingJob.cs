namespace Ucli.Editor
{
    /// <summary>A job a long-running tool started: its id, the wire type that reports it, and how often to ask.</summary>
    public sealed class UcliPendingJob
    {
        public UcliPendingJob(string jobId, string pollType, double intervalS)
        {
            JobId = jobId;
            PollType = pollType;
            IntervalS = intervalS;
        }

        public string JobId { get; }

        public string PollType { get; }

        public double IntervalS { get; }
    }
}
