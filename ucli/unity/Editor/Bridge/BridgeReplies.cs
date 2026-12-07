using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge
{
    /// <summary>
    /// The bridge's reply frames (the agent's reply shape): `{"status":"success","result":{"success","message","data"}}`,
    /// a tool failure `result.success:false` + `error`, a pending job `result.pending`.
    /// </summary>
    internal static class BridgeReplies
    {
        public static string From(UcliToolResult result)
        {
            if (!result.IsSuccess) return Failure(result.Error, result.Data);
            var job = result.PendingJob;
            return job == null
                ? Success(result.Data, result.Message)
                : Pending(job.JobId, job.PollType, job.IntervalS, result.Data, result.Message);
        }

        public static string Success(object data, string message)
        {
            var result = new JObject { ["success"] = true, ["message"] = message ?? "ok" };
            if (data != null) result["data"] = ToToken(data);
            return Wrap(result);
        }

        public static string Failure(string error, object data)
        {
            var result = new JObject { ["success"] = false, ["error"] = error };
            if (data != null) result["data"] = ToToken(data);
            return Wrap(result);
        }

        /// <summary>
        /// A long-running handler's answer: the client polls `pollType` with `{"job_id"}` until `pending` is gone. The
        /// data (the job so far) and the message travel next to it.
        /// </summary>
        public static string Pending(string jobId, string pollType, double intervalS, object data = null, string message = null)
        {
            var result = new JObject { ["success"] = true, ["message"] = message ?? "pending" };
            if (data != null) result["data"] = ToToken(data);
            result["pending"] = new JObject { ["job_id"] = jobId, ["poll"] = pollType, ["interval_s"] = intervalS };
            return Wrap(result);
        }

        private static JToken ToToken(object data) => data as JToken ?? JToken.FromObject(data);

        private static string Wrap(JObject result) =>
            new JObject { ["status"] = "success", ["result"] = result }.ToString(Formatting.None);
    }
}
