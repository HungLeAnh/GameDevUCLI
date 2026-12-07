using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Several builds run one after another.</summary>
    internal sealed class BatchJob
    {
        public BatchJob(string jobId)
        {
            JobId = jobId;
        }

        public string JobId { get; }
        public BuildJobState State { get; set; } = BuildJobState.Pending;
        public List<BuildJob> Children { get; } = new List<BuildJob>();
        public int CurrentIndex { get; set; } = -1;

        public bool IsActive => State == BuildJobState.Pending || State == BuildJobState.Building;

        public JObject ToStatus() => new JObject
        {
            ["job_id"] = JobId,
            ["result"] = State.ToString().ToLowerInvariant(),
            ["completed"] = Children.Count(child => child.IsFinished),
            ["total"] = Children.Count,
            ["current_build"] = Children.FirstOrDefault(child => child.State == BuildJobState.Building)?.JobId,
            ["builds"] = new JArray(Children.Select(child => child.ToStatus())),
        };
    }
}
