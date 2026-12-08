using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The answer `refresh` and `tests run` give while a test run is going: retry later. Shared here so neither area
    /// reaches into the other for it.
    /// </summary>
    internal static class TestsBusy
    {
        public const string Reason = "tests_running";
        public const int RetryAfterMs = 5000;

        public static UcliToolResult Reply() =>
            UcliToolResult.Fail(Reason, new JObject { ["reason"] = Reason, ["retry_after_ms"] = RetryAfterMs });
    }
}
