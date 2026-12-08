using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor
{
    /// <summary>
    /// Logic of the wire type `console.read` (UcliOwnTools adds the action): count | read. Lets a client keep a cursor into the console.
    /// read params: from (first entry index), types (error|warning|log|all; array or csv), grep (regex, case-insensitive),
    /// limit (newest entries kept). Returns {count, entries:[{i, type, msg, file, line}]}; count is the whole
    /// console size, i.e. the next cursor.
    /// </summary>
    public static class UcliConsoleOps
    {

        public static UcliToolResult Run(JObject @params)
        {
            @params = UcliToolArgs.Normalize(@params);
            var action = UcliToolArgs.Action(@params);
            try
            {
                switch (action)
                {
                    case "count": return UcliToolResult.Ok(new JObject { ["count"] = UcliLogEntries.Count() });
                    case "read": return Read(@params);
                    default: return UcliToolResult.Fail(UcliToolArgs.UnknownAction(action, "count|read"));
                }
            }
            catch (ArgumentException ex) { return UcliToolResult.Fail(ex.Message); }
            catch (Exception ex) { return UcliToolResult.Fail($"{ex.GetType().Name}: {ex.Message}"); }
        }

        private static UcliToolResult Read(JObject @params)
        {
            var types = ParseTypes(@params["types"]);
            var grep = ParseGrep(@params["grep"]?.ToString());
            var limit = UcliToolArgs.Limit(@params);
            var from = @params["from"]?.Value<int>() ?? 0;
            var count = UcliLogEntries.Count();
            var entries = from > count
                ? new List<ConsoleEntry>()
                : UcliLogEntries.Read(from, entry => Accepts(entry, types, grep));
            var kept = entries.Skip(Math.Max(0, entries.Count - limit)).Select(ToJson);
            return UcliToolResult.Ok(new JObject { ["count"] = count, ["entries"] = new JArray(kept) });
        }

        private static bool Accepts(ConsoleEntry entry, HashSet<string> types, Regex grep)
        {
            return (types == null || types.Contains(entry.Type)) && (grep == null || grep.IsMatch(entry.Message));
        }

        private static HashSet<string> ParseTypes(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return null;
            var names = token is JArray array ? array.Select(t => t.ToString()) : token.ToString().Split(',');
            var types = new HashSet<string>(names.Select(n => n.Trim().ToLowerInvariant()).Where(n => n.Length > 0));
            return types.Count == 0 || types.Contains("all") ? null : types;
        }

        private static Regex ParseGrep(string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return null;
            try { return new Regex(pattern, RegexOptions.IgnoreCase); }
            catch (ArgumentException ex) { throw new ArgumentException($"invalid grep pattern: {ex.Message}"); }
        }

        private static JObject ToJson(ConsoleEntry entry) => new JObject
        {
            ["i"] = entry.Index, ["type"] = entry.Type, ["msg"] = entry.Message, ["file"] = entry.File, ["line"] = entry.Line,
        };
    }
}
