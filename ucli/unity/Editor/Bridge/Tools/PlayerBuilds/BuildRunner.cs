using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Runs build jobs one at a time on the Editor's next update (a build blocks the Editor, so the request that asked for it
    /// has already been answered). A batch starts its next child when the previous one has ended.
    /// </summary>
    internal static class BuildRunner
    {
        public const double SingleIntervalS = 5.0;
        public const double BatchIntervalS = 10.0;
        private static IBuildExecutor executor = new UnityBuildExecutor();
        private static Action<Action> scheduler = action => EditorApplication.delayCall += () => action();
        private static Func<DateTime> clock = () => DateTime.UtcNow;

        public static IBuildExecutor Executor => executor;

        /// <summary>Test seam: an executor, a scheduler (runs an action when the test says) and a clock of the test's own.</summary>
        internal static void Use(IBuildExecutor replacement, Action<Action> schedule, Func<DateTime> now)
        {
            executor = replacement;
            scheduler = schedule ?? scheduler;
            clock = now ?? clock;
            BuildJobStore.Clear();
        }

        internal static void UseUnity()
        {
            executor = new UnityBuildExecutor();
            scheduler = action => EditorApplication.delayCall += () => action();
            clock = () => DateTime.UtcNow;
            BuildJobStore.Clear();
        }

        /// <summary>Queues one build; the reply is pending on `build.status`.</summary>
        public static UcliToolResult Schedule(BuildJob job, BuildInvocation invocation, string verb)
        {
            Queue(job, invocation, null);
            return UcliToolResult.Pending(job.JobId, BuildOps.StatusType, SingleIntervalS,
                new JObject { ["job_id"] = job.JobId, ["platform"] = job.Target.ToString() },
                $"{verb} scheduled for {job.Target}. Polling for completion...");
        }

        /// <summary>Starts a batch; `invocationFor` gives the invocation of the child at an index.</summary>
        public static UcliToolResult ScheduleBatch(BatchJob batch, Func<BuildJob, BuildInvocation> invocationFor)
        {
            batch.State = BuildJobState.Building;
            BuildJobStore.Add(batch);
            foreach (var child in batch.Children) BuildJobStore.Add(child);
            Next(batch, invocationFor);
            return UcliToolResult.Pending(batch.JobId, BuildOps.StatusType, BatchIntervalS,
                new JObject { ["job_id"] = batch.JobId, ["total"] = batch.Children.Count },
                $"Batch build started ({batch.Children.Count} builds).");
        }

        private static void Next(BatchJob batch, Func<BuildJob, BuildInvocation> invocationFor)
        {
            batch.CurrentIndex++;
            if (batch.State == BuildJobState.Cancelled)
            {
                for (var i = batch.CurrentIndex; i < batch.Children.Count; i++) batch.Children[i].State = BuildJobState.Skipped;
                return;
            }
            if (batch.CurrentIndex >= batch.Children.Count)
            {
                batch.State = batch.Children.Any(child => child.State == BuildJobState.Failed) ? BuildJobState.Failed : BuildJobState.Succeeded;
                return;
            }
            var current = batch.Children[batch.CurrentIndex];
            Queue(current, invocationFor(current), () => Next(batch, invocationFor));
        }

        private static void Queue(BuildJob job, BuildInvocation invocation, Action done)
        {
            job.State = BuildJobState.Pending;
            BuildJobStore.Add(job);
            scheduler(() =>
            {
                Run(job, invocation);
                done?.Invoke();
            });
        }

        private static void Run(BuildJob job, BuildInvocation invocation)
        {
            if (job.State != BuildJobState.Pending) return;
            job.State = BuildJobState.Building;
            job.StartedAt = clock();
            try
            {
                var outcome = executor.Build(invocation);
                job.CompletedAt = clock();
                job.TotalSizeMb = outcome.SizeMb;
                job.TotalErrors = outcome.Errors;
                job.TotalWarnings = outcome.Warnings;
                job.State = outcome.Succeeded ? BuildJobState.Succeeded : BuildJobState.Failed;
                job.ErrorMessage = outcome.Succeeded ? null : outcome.Error;
            }
            catch (Exception ex)
            {
                job.State = BuildJobState.Failed;
                job.CompletedAt = clock();
                job.ErrorMessage = ex.Message;
            }
            BuildJobStore.SetLastCompleted(job);
            if (job.State == BuildJobState.Succeeded)
            {
                Debug.Log($"[ucli build] Build succeeded: {job.Target} -> {job.OutputPath} ({job.TotalSizeMb} MB, {(job.CompletedAt.Value - job.StartedAt).TotalSeconds:F1}s)");
            }
            else
            {
                Debug.LogError($"[ucli build] Build failed: {job.Target} - {job.ErrorMessage}");
            }
        }
    }
}
