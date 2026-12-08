using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>One finding of `script validate`: where, how bad, what.</summary>
    internal sealed class ScriptDiagnostic
    {
        public const string Error = "error";

        public ScriptDiagnostic(int line, string severity, string message)
        {
            Line = line;
            Severity = severity;
            Message = message;
        }

        /// <summary>1-based; 0 when the finding is not about one line.</summary>
        public int Line { get; }

        public string Severity { get; }

        public string Message { get; }

        public bool IsError => Severity == Error;

        public JObject ToJson() => new JObject { ["line"] = Line, ["col"] = 0, ["severity"] = Severity, ["message"] = Message };
    }
}
