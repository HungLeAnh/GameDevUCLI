using System;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>One test's result at the end of a run (`result.results[]`).</summary>
    internal sealed class TestLeafResult
    {
        public TestLeafResult(string name, string fullName, string state, double durationSeconds, string message, string stackTrace,
            string output)
        {
            Name = name;
            FullName = fullName;
            State = state;
            DurationSeconds = durationSeconds;
            Message = message;
            StackTrace = stackTrace;
            Output = output;
        }

        public string Name { get; }

        public string FullName { get; }

        /// <summary>The Test Runner's result state: `Passed`, `Failed`, `Failed:Error`, `Skipped:Ignored`, `Inconclusive`, ...</summary>
        public string State { get; }

        public double DurationSeconds { get; }

        public string Message { get; }

        public string StackTrace { get; }

        public string Output { get; }

        public bool Passed => string.Equals(State, "Passed", StringComparison.OrdinalIgnoreCase);

        public JObject ToJson() => new JObject
        {
            ["name"] = Name,
            ["fullName"] = FullName,
            ["state"] = State,
            ["durationSeconds"] = DurationSeconds,
            ["message"] = Message,
            ["stackTrace"] = StackTrace,
            ["output"] = Output,
        };
    }
}
