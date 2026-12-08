using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>A finished run: its summary and the tests that did not pass (passed ones are not kept).</summary>
    internal sealed class TestRunOutcome
    {
        public TestRunOutcome(TestRunSummary summary, IEnumerable<TestLeafResult> leaves)
        {
            Summary = summary;
            Leaves = (leaves ?? Enumerable.Empty<TestLeafResult>()).Where(leaf => !leaf.Passed).ToList();
        }

        public TestRunSummary Summary { get; }

        public IReadOnlyList<TestLeafResult> Leaves { get; }

        /// <summary>`{mode, summary, results}`; `results` lists the tests that did not pass, or is null when not asked for.</summary>
        public JObject ToJson(string mode, bool includeFailedTests) => new JObject
        {
            ["mode"] = mode,
            ["summary"] = Summary.ToJson(),
            ["results"] = includeFailedTests ? new JArray(Leaves.Select(leaf => leaf.ToJson())) : null,
        };
    }
}
