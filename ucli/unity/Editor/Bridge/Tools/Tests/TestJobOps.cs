using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditorInternal;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `test.job` (keys `job_id`, `includeFailedTests`): the job `test.run` started, as tests/fixtures/test_job_*.json; still
    /// `pending` (poll `test.job` again) while it runs.
    /// </summary>
    internal static class TestJobOps
    {
        public const string RetrievedMessage = "Test job status retrieved.";
        public const string MissingJobId = "Missing required parameter 'job_id'.";
        public const string UnknownJob = "Unknown job_id.";

        public static UcliToolResult Get(JObject parameters)
        {
            var jobId = parameters?["job_id"]?.ToString();
            if (string.IsNullOrWhiteSpace(jobId)) return UcliToolResult.Fail(MissingJobId);
            var now = TestJobStore.Now();
            var compiling = EditorApplication.isCompiling;
            var updating = EditorApplication.isUpdating;
            var job = TestJobStore.Editor.Find(jobId, now, compiling || updating);
            if (job == null) return UcliToolResult.Fail(UnknownJob);
            var json = job.ToJson(new TestJobView(now, InternalEditorUtility.isApplicationActive, compiling, updating,
                IncludeFailedTests(parameters)));
            return job.IsRunning
                ? UcliToolResult.Pending(job.JobId, TestTools.Job, TestRunOps.PollIntervalS, json, RetrievedMessage)
                : UcliToolResult.Ok(json, RetrievedMessage);
        }

        public static bool IncludeFailedTests(JObject parameters)
        {
            var token = parameters?["includeFailedTests"];
            if (token == null || token.Type == JTokenType.Null) return false;
            return token.Type == JTokenType.Boolean ? (bool)token : bool.TryParse(token.ToString(), out var value) && value;
        }
    }
}
