using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `prof get-counters`: counter values of a category. Recorders need Editor frames to collect a sample, so the first
    /// request starts them and answers a pending job; the client polls `prof.get-counters` with the job id, and once
    /// <see cref="FramesToWait"/> Editor updates have passed the answer carries `{category, counters}`, where each counter
    /// gives its value, `&lt;name&gt;_valid` and `&lt;name&gt;_unit`. A job not polled for a minute is dropped.
    /// </summary>
    internal static class ProfilerCounterOps
    {
        public const string WireType = "prof.get-counters";
        public const int FramesToWait = 2;
        public const double PollIntervalS = 0.1;
        private static readonly TimeSpan Abandoned = TimeSpan.FromMinutes(1);
        private static readonly Dictionary<string, CounterJob> Jobs = new Dictionary<string, CounterJob>();
        private static int _updates;
        private static bool _counting;

        /// <summary>`category` (required), `counters` (names; default every counter of the category), or `job_id` to poll a job.</summary>
        public static UcliToolResult Get(JObject p)
        {
            DropAbandonedJobs();
            var jobId = ParamReader.TextOf(p, "job_id");
            if (!string.IsNullOrEmpty(jobId)) return Poll(jobId);

            var categoryName = ParamReader.TextOf(p, "category");
            if (string.IsNullOrEmpty(categoryName)) return UcliToolResult.Fail("'category' parameter is required.");
            if (!ProfilerCategories.TryResolve(categoryName, out var category, out var error)) return UcliToolResult.Fail(error);
            var names = ParamReader.Strings(p, "counters").ToList();
            if (names.Count == 0) names = ProfilerCategories.Counters(category).Select(description => description.Name).ToList();
            if (names.Count == 0)
            {
                return UcliToolResult.Ok(new JObject { ["category"] = categoryName, ["counters"] = new JObject() }, $"No counters found in category '{categoryName}'.");
            }

            CountUpdates();
            var job = new CounterJob("counters-" + Guid.NewGuid().ToString("N").Substring(0, 12), categoryName, names,
                names.Select(name => ProfilerRecorder.StartNew(category, name)).ToList(), _updates);
            Jobs[job.Id] = job;
            EditorApplication.QueuePlayerLoopUpdate();
            return UcliToolResult.Pending(job.Id, WireType, PollIntervalS, null, $"Recording {names.Count} counter(s) from '{categoryName}'.");
        }

        private static UcliToolResult Poll(string jobId)
        {
            if (!Jobs.TryGetValue(jobId, out var job)) return UcliToolResult.Fail($"Unknown counter job '{jobId}' (it finished, was dropped, or the Editor reloaded scripts).");
            job.LastPolled = DateTime.UtcNow;
            if (_updates - job.StartedAtUpdate < FramesToWait)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                return UcliToolResult.Pending(job.Id, WireType, PollIntervalS, null, $"Recording {job.Names.Count} counter(s) from '{job.Category}'.");
            }
            Jobs.Remove(jobId);
            var counters = new JObject();
            try
            {
                for (var i = 0; i < job.Names.Count; i++)
                {
                    var recorder = job.Recorders[i];
                    var name = job.Names[i];
                    var valid = recorder.Valid;
                    counters[name] = !valid ? 0L : recorder.Count > 0 ? recorder.GetSample(0).Value : recorder.CurrentValue;
                    counters[name + "_valid"] = valid;
                    counters[name + "_unit"] = valid ? recorder.UnitType.ToString() : "Unknown";
                }
            }
            finally
            {
                job.Dispose();
            }
            var data = new JObject { ["category"] = job.Category, ["counters"] = counters };
            return UcliToolResult.Ok(data, $"Captured {job.Names.Count} counter(s) from '{job.Category}'.");
        }

        private static void CountUpdates()
        {
            if (_counting) return;
            _counting = true;
            EditorApplication.update += () => _updates++;
        }

        private static void DropAbandonedJobs()
        {
            var now = DateTime.UtcNow;
            foreach (var job in Jobs.Values.Where(job => now - job.LastPolled > Abandoned).ToList())
            {
                Jobs.Remove(job.Id);
                job.Dispose();
            }
        }

        private sealed class CounterJob : IDisposable
        {
            public CounterJob(string id, string category, List<string> names, List<ProfilerRecorder> recorders, int startedAtUpdate)
            {
                Id = id;
                Category = category;
                Names = names;
                Recorders = recorders;
                StartedAtUpdate = startedAtUpdate;
                LastPolled = DateTime.UtcNow;
            }

            public string Id { get; }
            public string Category { get; }
            public List<string> Names { get; }
            public List<ProfilerRecorder> Recorders { get; }
            public int StartedAtUpdate { get; }
            public DateTime LastPolled { get; set; }

            public void Dispose()
            {
                foreach (var recorder in Recorders) recorder.Dispose();
            }
        }
    }
}
