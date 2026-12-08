using System;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>One player build: what it builds, when it ran, and how it ended.</summary>
    internal sealed class BuildJob
    {
        public string JobId { get; }
        public BuildTarget Target { get; }
        public string OutputPath { get; }
        public BuildJobState State { get; set; } = BuildJobState.Pending;

        /// <summary>Set when the build begins; null for a build that never began.</summary>
        public DateTime? Began { get; private set; }

        /// <summary>Set when the build ended or was dropped before it began.</summary>
        public DateTime? Ended { get; private set; }

        /// <summary>The report's figures; null until the executor answered.</summary>
        public BuildOutcome Outcome { get; private set; }

        public string Failure { get; private set; }

        public BuildJob(string id, BuildTarget target, string output)
        {
            JobId = id;
            Target = target;
            OutputPath = output;
        }

        public bool IsActive => State == BuildJobState.Pending || State == BuildJobState.Building;

        /// <summary>Every state but the two active ones is an end.</summary>
        public bool IsFinished => !IsActive;

        public void Begin(DateTime now)
        {
            State = BuildJobState.Building;
            Began = now;
        }

        public void Finish(BuildOutcome outcome, DateTime now)
        {
            Ended = now;
            Outcome = outcome;
            State = outcome.Succeeded ? BuildJobState.Succeeded : BuildJobState.Failed;
            Failure = outcome.Succeeded ? null : outcome.Error;
        }

        /// <summary>The executor threw: a failure with no report figures.</summary>
        public void Crash(string message, DateTime now)
        {
            Ended = now;
            State = BuildJobState.Failed;
            Failure = message;
        }

        /// <summary>Dropped while still queued.</summary>
        public void Drop(DateTime now)
        {
            Ended = now;
            State = BuildJobState.Cancelled;
        }

        /// <summary>The job as `build status` shows it.</summary>
        public JObject ToStatus()
        {
            var status = new JObject();
            status.Add("job_id", JobId);
            status.Add("result", State.ToString().ToLowerInvariant());
            status.Add("platform", Target.ToString());
            status.Add("output_path", OutputPath);
            if (Began.HasValue) status.Add("started_at", Began.Value.ToString("O"));
            if (Ended.HasValue)
            {
                // A job dropped before it began counts from DateTime's zero, which is what MCP's reply shows too.
                var from = Began ?? default(DateTime);
                status.Add("duration_seconds", new JValue(Ended.Value.Subtract(from).TotalSeconds));
                status.Add("completed_at", Ended.Value.ToString("O"));
            }
            if (State == BuildJobState.Succeeded || State == BuildJobState.Failed)
            {
                var figures = Outcome ?? new BuildOutcome();
                status.Add("total_size_mb", new JValue(figures.SizeMb));
                status.Add("errors", figures.Errors);
                status.Add("warnings", figures.Warnings);
            }
            if (!string.IsNullOrEmpty(Failure)) status.Add("error", Failure);
            return status;
        }
    }
}
