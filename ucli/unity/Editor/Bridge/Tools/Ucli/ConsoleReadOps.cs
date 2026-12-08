using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `console` (also `console errors | log | all`) and `console clear`. read params: types (array or csv of error | warning |
    /// log | exception | assert | all; default error + warning), filterText (substring, any case), count (stop after N matches,
    /// oldest first), format (`json` = {type, message, file, line, stackTrace} entries, `plain` = message strings).
    /// Answers the matching entries with the message `Retrieved N log entries.`; an exception or an assert counts as an error.
    /// </summary>
    internal static class ConsoleReadOps
    {
        public const string ClearedMessage = "Console cleared successfully.";
        private static readonly string[] AllTypes = { "error", "warning", "log" };

        public static UcliToolResult Read(JObject parameters)
        {
            parameters = UcliToolArgs.Normalize(parameters);
            var wanted = WantedTypes(parameters["types"]);
            var filter = parameters["filterText"]?.ToString();
            var count = parameters["count"]?.Type == JTokenType.Null ? (int?)null : parameters["count"]?.Value<int?>();
            var asPlainText = string.Equals(parameters["format"]?.ToString(), "plain", StringComparison.OrdinalIgnoreCase);
            try
            {
                var matches = UcliLogEntries.Read(0, entry => Accepts(entry, wanted, filter));
                var shown = (count.HasValue ? matches.Take(Math.Max(0, count.Value)) : matches).Select(e => asPlainText ? Plain(e) : Detailed(e));
                var entries = new JArray(shown);
                return UcliToolResult.Ok(entries, $"Retrieved {entries.Count} log entries.");
            }
            catch (InvalidOperationException ex)
            {
                return UcliToolResult.Fail(ex.Message);
            }
        }

        public static UcliToolResult Clear()
        {
            try
            {
                UcliLogEntries.Clear();
                return UcliToolResult.Ok(null, ClearedMessage);
            }
            catch (InvalidOperationException ex)
            {
                return UcliToolResult.Fail($"Failed to clear console: {ex.Message}");
            }
        }

        private static HashSet<string> WantedTypes(JToken token)
        {
            var names = token is JArray array ? array.Select(t => t.ToString())
                : token == null || token.Type == JTokenType.Null ? new[] { "error", "warning" }
                : token.ToString().Split(',');
            var types = new HashSet<string>(names.Select(n => n.Trim().ToLowerInvariant()).Where(n => n.Length > 0));
            return types.Contains("all") ? new HashSet<string>(AllTypes) : types;
        }

        private static bool Accepts(ConsoleEntry entry, HashSet<string> wanted, string filter)
        {
            if (string.IsNullOrEmpty(entry.FullMessage)) return false;
            if (!IsWanted(entry.Kind, wanted)) return false;
            return string.IsNullOrEmpty(filter) || entry.FullMessage.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsWanted(string kind, HashSet<string> wanted)
        {
            var name = kind.ToLowerInvariant();
            if (name == "exception" || name == "assert") return wanted.Contains("error") || wanted.Contains(name);
            return wanted.Contains(name);
        }

        private static JToken Plain(ConsoleEntry entry) => SplitStack(entry.FullMessage).Message;

        private static JObject Detailed(ConsoleEntry entry) => new JObject
        {
            ["type"] = entry.Kind,
            ["message"] = SplitStack(entry.FullMessage).Message,
            ["file"] = entry.File,
            ["line"] = entry.Line,
            ["stackTrace"] = JValue.CreateNull(),
        };

        /// <summary>Unity appends the stack trace to the message: the message is the lines before the first one that looks like a stack frame.</summary>
        internal static (string Message, string StackTrace) SplitStack(string full)
        {
            var lines = full.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (var i = 1; i < lines.Length; i++)
            {
                if (!LooksLikeStackFrame(lines[i])) continue;
                return (string.Join("\n", lines.Take(i)), string.Join("\n", lines.Skip(i)));
            }
            return (string.Join("\n", lines), null);
        }

        private static bool LooksLikeStackFrame(string line)
        {
            var text = line.TrimStart();
            if (text.StartsWith("at ") || text.StartsWith("UnityEngine.") || text.StartsWith("UnityEditor.") || text.Contains("(at ")) return true;
            return text.Length > 0 && char.IsUpper(text[0]) && text.Contains('.');
        }
    }
}
