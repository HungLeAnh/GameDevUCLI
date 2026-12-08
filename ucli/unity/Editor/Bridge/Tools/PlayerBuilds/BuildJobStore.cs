using System;
using System.Collections.Generic;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The build and batch jobs of this Editor session (a domain reload empties it, as an Editor restart would).</summary>
    internal static class BuildJobStore
    {
        public const int MaxRetained = 50;
        private static readonly Dictionary<string, BuildJob> Builds = new Dictionary<string, BuildJob>();
        private static readonly Dictionary<string, BatchJob> Batches = new Dictionary<string, BatchJob>();

        public static BuildJob LastCompleted { get; private set; }

        public static string NewJobId() => ("build-" + Guid.NewGuid().ToString("N")).Substring(0, 16);

        public static string NewBatchId() => ("batch-" + Guid.NewGuid().ToString("N")).Substring(0, 16);

        public static void Add(BuildJob job) => Builds[job.JobId] = job;

        public static void Add(BatchJob batch) => Batches[batch.JobId] = batch;

        public static BuildJob Build(string jobId) => jobId != null && Builds.TryGetValue(jobId, out var job) ? job : null;

        public static BatchJob Batch(string jobId) => jobId != null && Batches.TryGetValue(jobId, out var batch) ? batch : null;

        public static void SetLastCompleted(BuildJob job)
        {
            LastCompleted = job;
            Prune();
        }

        public static void Clear()
        {
            Builds.Clear();
            Batches.Clear();
            LastCompleted = null;
        }

        private static void Prune()
        {
            if (Builds.Count <= MaxRetained) return;
            var drop = new List<string>();
            foreach (var entry in Builds)
            {
                if (!entry.Value.IsActive && entry.Value != LastCompleted) drop.Add(entry.Key);
            }
            foreach (var key in drop)
            {
                Builds.Remove(key);
                if (Builds.Count <= MaxRetained / 2) break;
            }
            var emptied = new List<string>();
            foreach (var entry in Batches)
            {
                if (entry.Value.IsActive) continue;
                entry.Value.Children.RemoveAll(child => !Builds.ContainsKey(child.JobId));
                if (entry.Value.Children.Count == 0) emptied.Add(entry.Key);
            }
            foreach (var key in emptied) Batches.Remove(key);
        }
    }
}
