using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>A failed test as the job records it while the run goes on (`progress.failures_so_far`).</summary>
    internal sealed class TestFailure
    {
        public TestFailure(string fullName, string message)
        {
            FullName = fullName;
            Message = message;
        }

        public string FullName { get; }

        public string Message { get; }

        public JObject ToJson() => new JObject { ["full_name"] = FullName, ["message"] = Message };
    }
}
