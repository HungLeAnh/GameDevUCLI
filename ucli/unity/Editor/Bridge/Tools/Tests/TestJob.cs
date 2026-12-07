using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// One test run started through `test.run`: its state and progress, changed only by <see cref="TestJobStore"/> (which
    /// keeps it in SessionState), and the JSON `test.job` answers (the shape of tests/fixtures/test_job_*.json).
    /// </summary>
    internal sealed class TestJob
    {
        public const string Running = "running";
        public const string Succeeded = "succeeded";
        public const string Failed = "failed";

        public string JobId { get; set; }

        public string Status { get; set; }

        public string Mode { get; set; }

        public long StartedUnixMs { get; set; }

        public long? FinishedUnixMs { get; set; }

        public long LastUpdateUnixMs { get; set; }

        /// <summary>Tests in the run; null until the Test Runner reports the run started.</summary>
        public int? Total { get; set; }

        public int Completed { get; set; }

        public string CurrentTestFullName { get; set; }

        public long? CurrentTestStartedUnixMs { get; set; }

        public string LastFinishedTestFullName { get; set; }

        public long? LastFinishedUnixMs { get; set; }

        public List<TestFailure> Failures { get; set; } = new List<TestFailure>();

        public string Error { get; set; }

        public TestRunOutcome Outcome { get; set; }

        [JsonIgnore]
        public bool IsRunning => Status == Running;

        public JObject ToJson(TestJobView view)
        {
            var stuck = IsStuck(view.NowMs);
            return new JObject
            {
                ["job_id"] = JobId,
                ["status"] = Status,
                ["mode"] = Mode,
                ["started_unix_ms"] = StartedUnixMs,
                ["finished_unix_ms"] = FinishedUnixMs,
                ["last_update_unix_ms"] = LastUpdateUnixMs,
                ["progress"] = new JObject
                {
                    ["completed"] = Completed,
                    ["total"] = Total,
                    ["current_test_full_name"] = Text(CurrentTestFullName),
                    ["current_test_started_unix_ms"] = CurrentTestStartedUnixMs,
                    ["last_finished_test_full_name"] = Text(LastFinishedTestFullName),
                    ["last_finished_unix_ms"] = LastFinishedUnixMs,
                    ["stuck_suspected"] = stuck,
                    ["editor_is_focused"] = view.EditorFocused,
                    ["blocked_reason"] = Text(stuck ? BlockedReason(view) : null),
                    ["failures_so_far"] = new JArray(Failures.Select(failure => failure.ToJson())),
                    ["failures_capped"] = Failures.Count >= TestJobStore.FailureCap,
                },
                ["error"] = Text(Error),
                ["result"] = Status == Succeeded ? Outcome?.ToJson(Mode, view.IncludeFailedTests) : null,
            };
        }

        /// <summary>A JSON null for a missing text (a null string would make a string-typed token).</summary>
        private static JToken Text(string value) => value == null ? JValue.CreateNull() : new JValue(value);

        /// <summary>A running test that has taken longer than <see cref="TestJobStore.StuckAfterMs"/>.</summary>
        private bool IsStuck(long nowMs) =>
            IsRunning && !string.IsNullOrWhiteSpace(CurrentTestFullName) && CurrentTestStartedUnixMs.HasValue
            && nowMs - CurrentTestStartedUnixMs.Value > TestJobStore.StuckAfterMs;

        /// <summary>The likeliest reason a test is stuck: an unfocused Editor runs its loop rarely.</summary>
        private static string BlockedReason(TestJobView view)
        {
            if (!view.EditorFocused) return "editor_unfocused";
            if (view.Compiling) return "compiling";
            return view.Updating ? "asset_import" : "unknown";
        }
    }
}
