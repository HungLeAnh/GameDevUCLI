using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor
{
    /// <summary>
    /// What a ucli tool's logic returns, free of any bridge type: success (message + optional data), an error (+ optional
    /// detail data), or a pending job the client polls. BridgeReplies maps it to the bridge's reply.
    /// </summary>
    public sealed class UcliToolResult
    {
        private UcliToolResult(bool isSuccess, string message, JToken data, string error, UcliPendingJob pendingJob = null)
        {
            IsSuccess = isSuccess;
            Message = message;
            Data = data;
            Error = error;
            PendingJob = pendingJob;
        }

        public bool IsSuccess { get; }

        public string Message { get; }

        public JToken Data { get; }

        public string Error { get; }

        /// <summary>The job a long-running tool started, when the tool is not done yet; null for a final result.</summary>
        public UcliPendingJob PendingJob { get; }

        public bool IsPending => PendingJob != null;

        public static UcliToolResult Ok(JToken data = null, string message = "ok") => new UcliToolResult(true, message, data, null);

        public static UcliToolResult Fail(string error, JToken data = null) => new UcliToolResult(false, null, data, error);

        /// <summary>
        /// The tool is still working on job <paramref name="jobId"/>: the client polls <paramref name="pollType"/> with
        /// `{"job_id"}` every <paramref name="intervalS"/> seconds until an answer is no longer pending.
        /// </summary>
        public static UcliToolResult Pending(string jobId, string pollType, double intervalS, JToken data = null, string message = "pending") =>
            new UcliToolResult(true, message, data, null, new UcliPendingJob(jobId, pollType, intervalS));

        /// <summary>The `{total, items:[line]}` payload shared by the list-returning tools; only the first `limit` lines are shown.</summary>
        public static UcliToolResult Items(IReadOnlyList<string> lines, int limit)
        {
            var shown = new JArray();
            for (var i = 0; i < lines.Count && i < limit; i++) shown.Add(lines[i]);
            return Ok(new JObject { ["total"] = lines.Count, ["items"] = shown });
        }
    }
}
