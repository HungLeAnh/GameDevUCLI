using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Several builds run one after another.</summary>
    internal sealed class BatchJob
    {
        public string JobId { get; }
        public List<BuildJob> Children { get; } = new List<BuildJob>();
        public BuildJobState State { get; set; } = BuildJobState.Pending;

        /// <summary>The child the runner reached last; -1 before the first.</summary>
        public int Cursor { get; private set; } = -1;

        public BatchJob(string jobId)
        {
            JobId = jobId;
        }

        public bool IsActive => State == BuildJobState.Pending || State == BuildJobState.Building;

        /// <summary>Moves on to the next child: null when there is none (or the batch was cancelled, which skips the rest).</summary>
        public BuildJob Advance()
        {
            Cursor++;
            if (State == BuildJobState.Cancelled)
            {
                foreach (var left in Children.Skip(Cursor)) left.State = BuildJobState.Skipped;
                return null;
            }
            if (Cursor < Children.Count) return Children[Cursor];
            State = Children.Exists(child => child.State == BuildJobState.Failed) ? BuildJobState.Failed : BuildJobState.Succeeded;
            return null;
        }

        public JObject ToStatus()
        {
            var running = Children.Find(child => child.State == BuildJobState.Building);
            var status = new JObject();
            status.Add("job_id", JobId);
            status.Add("result", State.ToString().ToLowerInvariant());
            status.Add("completed", Children.Count(child => child.IsFinished));
            status.Add("total", Children.Count);
            status.Add("current_build", running?.JobId);
            status.Add("builds", new JArray(Children.Select(child => child.ToStatus())));
            return status;
        }
    }
}
