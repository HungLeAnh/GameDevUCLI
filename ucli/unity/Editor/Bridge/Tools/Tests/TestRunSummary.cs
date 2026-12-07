using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The counts of a finished run, from the Test Runner's root result.</summary>
    internal sealed class TestRunSummary
    {
        public TestRunSummary(int total, int passed, int failed, int skipped, double durationSeconds, string resultState)
        {
            Total = total;
            Passed = passed;
            Failed = failed;
            Skipped = skipped;
            DurationSeconds = durationSeconds;
            ResultState = resultState;
        }

        public int Total { get; }

        public int Passed { get; }

        public int Failed { get; }

        public int Skipped { get; }

        public double DurationSeconds { get; }

        public string ResultState { get; }

        public JObject ToJson() => new JObject
        {
            ["total"] = Total,
            ["passed"] = Passed,
            ["failed"] = Failed,
            ["skipped"] = Skipped,
            ["durationSeconds"] = DurationSeconds,
            ["resultState"] = ResultState,
        };
    }
}
