using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// One test's result at the end of a run, kept (and saved in SessionState) as the `result.results[]` entry it prints as.
    /// Only whether it passed is read back: passed tests are dropped from the outcome.
    /// </summary>
    internal sealed class TestLeafResult
    {
        [JsonProperty("entry")]
        private readonly JObject _entry;

        [JsonIgnore]
        public bool Passed => string.Equals((string)_entry["state"], "Passed", StringComparison.OrdinalIgnoreCase);

        /// <param name="state">The Test Runner's result state: `Passed`, `Failed`, `Failed:Error`, `Skipped:Ignored`, ...</param>
        public TestLeafResult(string name, string fullName, string state, double durationSeconds, string message, string stackTrace,
            string output)
            : this(new JObject
            {
                ["name"] = name,
                ["fullName"] = fullName,
                ["state"] = state,
                ["durationSeconds"] = durationSeconds,
                ["message"] = message,
                ["stackTrace"] = stackTrace,
                ["output"] = output,
            })
        {
        }

        [JsonConstructor]
        private TestLeafResult(JObject entry)
        {
            _entry = entry ?? new JObject();
        }

        public JObject ToJson() => (JObject)_entry.DeepClone();
    }
}
