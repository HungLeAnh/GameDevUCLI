using System;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>One player build: its target, where it goes, and how it ended.</summary>
    internal sealed class BuildJob
    {
        public BuildJob(string jobId, BuildTarget target, string outputPath)
        {
            JobId = jobId;
            Target = target;
            OutputPath = outputPath;
        }

        public string JobId { get; }
        public BuildJobState State { get; set; } = BuildJobState.Pending;
        public BuildTarget Target { get; }
        public string OutputPath { get; }
        public DateTime StartedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
        public string ErrorMessage { get; set; }
        public double TotalSizeMb { get; set; }
        public int TotalErrors { get; set; }
        public int TotalWarnings { get; set; }

        public bool IsActive => State == BuildJobState.Pending || State == BuildJobState.Building;

        public bool IsFinished => State == BuildJobState.Succeeded || State == BuildJobState.Failed
            || State == BuildJobState.Skipped || State == BuildJobState.Cancelled;

        /// <summary>The job as `build status` shows it.</summary>
        public JObject ToStatus()
        {
            var data = new JObject
            {
                ["job_id"] = JobId,
                ["result"] = State.ToString().ToLowerInvariant(),
                ["platform"] = Target.ToString(),
                ["output_path"] = OutputPath,
            };
            if (StartedAt != default) data["started_at"] = StartedAt.ToString("O");
            if (CompletedAt.HasValue)
            {
                data["duration_seconds"] = new JValue((CompletedAt.Value - StartedAt).TotalSeconds);
                data["completed_at"] = CompletedAt.Value.ToString("O");
            }
            if (State == BuildJobState.Succeeded || State == BuildJobState.Failed)
            {
                data["total_size_mb"] = new JValue(TotalSizeMb);
                data["errors"] = TotalErrors;
                data["warnings"] = TotalWarnings;
            }
            if (!string.IsNullOrEmpty(ErrorMessage)) data["error"] = ErrorMessage;
            return data;
        }
    }
}
