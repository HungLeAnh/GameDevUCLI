using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The counts of a finished run, from the Test Runner's root result, kept (and saved in SessionState) as the
    /// `result.summary` object it prints as. The failure count is read back to settle the job's status.
    /// </summary>
    internal sealed class TestRunSummary
    {
        [JsonProperty("counts")]
        private readonly JObject _counts;

        [JsonIgnore]
        public int Failed => (int?)_counts["failed"] ?? 0;

        public TestRunSummary(int total, int passed, int failed, int skipped, double durationSeconds, string resultState)
            : this(new JObject
            {
                ["total"] = total,
                ["passed"] = passed,
                ["failed"] = failed,
                ["skipped"] = skipped,
                ["durationSeconds"] = durationSeconds,
                ["resultState"] = resultState,
            })
        {
        }

        [JsonConstructor]
        private TestRunSummary(JObject counts)
        {
            _counts = counts ?? new JObject();
        }

        public JObject ToJson() => (JObject)_counts.DeepClone();
    }
}
