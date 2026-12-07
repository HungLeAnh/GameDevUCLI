using System;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge
{
    /// <summary>
    /// `bridge.batch`: runs up to <see cref="MaxCommands"/> commands, in order, on the main thread in one request.
    /// params: `commands` `[{type, params}]`, `stop_on_error`. The answer is `{results: [...]}` with one entry per command that
    /// ran: `{ok: true, result: {success, message, data}}` or `{ok: false, error[, data]}`. A command's failure does not
    /// fail the batch (the entry says so); more than the limit, or no list, is refused before anything runs. The batch knows
    /// the tool table and nothing about the tools in it.
    /// </summary>
    internal static class BatchTool
    {
        public const string WireType = "bridge.batch";
        public const int MaxCommands = 25;

        public static void Register(BridgeToolTable table)
        {
            table.RegisterBatch(WireType, parameters => Run(table, parameters), MaxCommands, "commands", "stop_on_error");
        }

        internal static UcliToolResult Run(BridgeToolTable table, JObject parameters)
        {
            if (!(parameters?["commands"] is JArray commands)) return UcliToolResult.Fail("'commands' is required: [{\"type\": ..., \"params\": {...}}].");
            if (commands.Count > MaxCommands) return UcliToolResult.Fail($"Too many commands: {commands.Count} (at most {MaxCommands} in one batch).");
            var stopOnError = ParamFlag(parameters["stop_on_error"]);

            var results = new JArray();
            foreach (var command in commands)
            {
                var entry = RunOne(table, command);
                results.Add(entry);
                if (stopOnError && !(bool)entry["ok"]) break;
            }
            return UcliToolResult.Ok(new JObject { ["results"] = results }, $"Ran {results.Count} of {commands.Count} command(s).");
        }

        private static JObject RunOne(BridgeToolTable table, JToken command)
        {
            var type = (command as JObject)?["type"]?.ToString();
            if (string.IsNullOrEmpty(type)) return Failed("a batch command needs a 'type'");
            if (type == WireType) return Failed($"{WireType} cannot be nested");
            if (!table.TryGet(type, out var tool)) return Failed(BridgeHost.UnknownToolPrefix + type);

            UcliToolResult result;
            try
            {
                result = tool.Handler(((JObject)command)["params"] as JObject ?? new JObject());
            }
            catch (Exception ex)
            {
                return Failed($"{type} failed: {ex.GetType().Name}: {ex.Message}");
            }
            if (result == null) return Failed($"{type} returned no result");
            if (!result.IsSuccess) return Failed(result.Error, result.Data);
            return new JObject { ["ok"] = true, ["result"] = JObject.Parse(BridgeReplies.From(result))["result"] };
        }

        private static JObject Failed(string error, JToken data = null)
        {
            var entry = new JObject { ["ok"] = false, ["error"] = error };
            if (data != null) entry["data"] = data;
            return entry;
        }

        private static bool ParamFlag(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return false;
            return token.Type == JTokenType.Boolean ? (bool)token : bool.TryParse(token.ToString(), out var value) && value;
        }
    }
}
