using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`test.clear` (no keys): ends a test job that can no longer finish (its run was killed) so `test.run` works again.</summary>
    internal static class TestClearOps
    {
        public const string NothingToClear = "No test job is running.";

        public static UcliToolResult Clear(JObject parameters)
        {
            var cleared = TestJobStore.Editor.ClearCurrent(TestJobStore.Now());
            return cleared == null
                ? UcliToolResult.Ok(new JObject(), NothingToClear)
                : UcliToolResult.Ok(new JObject { ["job_id"] = cleared.JobId, ["status"] = cleared.Status },
                    $"Cleared test job {cleared.JobId}.");
        }
    }
}
