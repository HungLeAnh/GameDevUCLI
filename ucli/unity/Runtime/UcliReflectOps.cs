using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ucli
{
    /// <summary>
    /// get | set | dump | find | invoke over UcliPath, returning the reply data both peers send:
    /// the Editor bridge (wire types `get`, `set`, ...) and the in-game agent. Bad input throws UcliPathException.
    /// params: expr, value (set), depth (dump), limit (find).
    /// </summary>
    public static class UcliReflectOps
    {
        public const string Actions = "get|set|dump|find|invoke";
        private const int DefaultDepth = 2;
        private const int DefaultFindLimit = 50;
        private const int DumpMaxItems = 20;

        /// <summary>The reply data of one action; null when an invoked method returns nothing.</summary>
        public static JObject Run(string action, JObject parameters)
        {
            var expr = parameters?["expr"]?.ToString();
            if (string.IsNullOrWhiteSpace(expr)) throw new UcliPathException("expr is required");
            switch ((action ?? "").ToLowerInvariant())
            {
                case "get": return ValueData(UcliPath.Resolve(expr));
                case "set": return Set(expr, parameters["value"]);
                case "dump": return Dump(expr, parameters["depth"]?.Value<int>() ?? DefaultDepth);
                case "find": return Find(expr, parameters["limit"]?.Value<int>() ?? DefaultFindLimit);
                case "invoke": return Invoke(expr);
                default: throw new UcliPathException($"unknown action '{action}' ({Actions})");
            }
        }

        private static JObject Set(string expr, JToken value)
        {
            if (value == null) throw new UcliPathException("value is required for set");
            UcliPath.Assign(expr, value.Type == JTokenType.String ? value.Value<string>() : value.ToString(Formatting.None));
            return ValueData(UcliPath.Resolve(expr));
        }

        private static JObject Dump(string expr, int depth)
        {
            return new JObject { ["text"] = UcliDump.Dump(UcliPath.Resolve(expr), depth, DumpMaxItems) };
        }

        private static JObject Find(string query, int limit)
        {
            var found = UcliFind.Search(query, limit);
            return new JObject { ["total"] = found.Total, ["items"] = new JArray(found.Lines) };
        }

        private static JObject Invoke(string callExpr)
        {
            var returned = UcliPath.Invoke(callExpr);
            return returned == null ? null : ValueData(returned);
        }

        private static JObject ValueData(object value)
        {
            return new JObject { ["value"] = UcliDump.FormatValue(value) };
        }
    }
}
