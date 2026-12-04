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
        public static string From(UcliToolResult result) =>
            result.IsSuccess ? Success(result.Data, result.Message) : Failure(result.Error, result.Data);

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

        /// <summary>A long-running handler's answer: the client polls `pollType` with `{"job_id"}` until `pending` is gone.</summary>
        public static string Pending(string jobId, string pollType, double intervalS)
        {
            var pending = new JObject { ["job_id"] = jobId, ["poll"] = pollType, ["interval_s"] = intervalS };
            return Wrap(new JObject { ["success"] = true, ["message"] = "pending", ["pending"] = pending });
        }

        private static JToken ToToken(object data) => data as JToken ?? JToken.FromObject(data);

        private static string Wrap(JObject result) =>
            new JObject { ["status"] = "success", ["result"] = result }.ToString(Formatting.None);
    }
}
