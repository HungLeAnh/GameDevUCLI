using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `test.list` (keys `mode` (both modes when absent), `filter`, `page_size`, `cursor`; `job_id` when polling): the
    /// tests the Test Runner knows, paged (see <see cref="TestTree"/>, <see cref="Paging"/>). The Test Runner builds its
    /// tree over later Editor updates, so the first answer is usually `pending` (poll `test.list` with the job id). The
    /// requests live in memory: a domain reload in between forgets them (the client then gets "Unknown job_id.").
    /// </summary>
    internal static class TestListOps
    {
        public const double PollIntervalS = 0.1;
        public const long GiveUpAfterMs = 30_000;
        public const string RetrievingMessage = "Retrieving the test list.";

        private static readonly Dictionary<string, TestListJob> Jobs = new Dictionary<string, TestListJob>();

        public static UcliToolResult Run(JObject parameters)
        {
            var jobId = parameters?["job_id"]?.ToString();
            if (!string.IsNullOrEmpty(jobId)) return Poll(jobId);
            if (!TestModes.TryParse(parameters?["mode"], null, out var mode, out var error)) return UcliToolResult.Fail(error);

            var modes = mode.HasValue ? new[] { mode.Value } : new[] { TestMode.EditMode, TestMode.PlayMode };
            var pageSize = Paging.PageSize(ParamReader.IntValue(parameters?["page_size"]), Paging.DefaultPageSize, Paging.MaxPageSize);
            var job = new TestListJob(Guid.NewGuid().ToString("N"), modes, parameters?["filter"]?.ToString(),
                ParamReader.IntValue(parameters?["cursor"]) ?? 0, pageSize, TestJobStore.Now());
            Jobs[job.Id] = job;
            RetrieveNext(job);
            return Answer(job);
        }

        private static UcliToolResult Poll(string jobId)
        {
            if (!Jobs.TryGetValue(jobId, out var job)) return UcliToolResult.Fail(TestJobOps.UnknownJob);
            if (!job.IsDone && TestJobStore.Now() - job.StartedMs > GiveUpAfterMs)
            {
                Jobs.Remove(jobId);
                return UcliToolResult.Fail($"the Test Runner did not list its tests within {GiveUpAfterMs / 1000} s");
            }
            return Answer(job);
        }

        private static UcliToolResult Answer(TestListJob job)
        {
            if (!job.IsDone) return UcliToolResult.Pending(job.Id, TestTools.List, PollIntervalS, null, RetrievingMessage);
            Jobs.Remove(job.Id);
            return job.Page();
        }

        /// <summary>Asks for the next mode's tree; its callback (maybe right away, maybe on a later update) asks for the one after.</summary>
        private static void RetrieveNext(TestListJob job)
        {
            var next = job.NextMode;
            if (!next.HasValue) return;
            var mode = next.Value;
            EditorTestRunner.Api.RetrieveTestList(mode, root =>
            {
                job.Received(mode, root == null ? null : TestNode.From(root));
                RetrieveNext(job);
            });
            EditorApplication.QueuePlayerLoopUpdate();
        }
    }
}
