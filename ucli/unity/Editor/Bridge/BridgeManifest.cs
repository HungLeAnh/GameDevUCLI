using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge
{
    /// <summary>
    /// `bridge.manifest`: the tool table as `[{type, params, pending}]`, sorted by type, each entry's param keys sorted (a batch entry adds `maxCommands`). The
    /// single source of truth for the wire contract: tests/fixtures/bridge_manifest.json is a copy that a C# test keeps equal
    /// to this, and the Python tests check every command's wire type and param keys against it.
    /// </summary>
    internal static class BridgeManifest
    {
        public const string WireType = "bridge.manifest";

        public static void Register(BridgeToolTable table)
        {
            table.Register(WireType, _ => UcliToolResult.Ok(Describe(table)));
        }

        private static JArray Describe(BridgeToolTable table)
        {
            var entries = table.Entries.OrderBy(e => e.WireType, StringComparer.Ordinal).Select(entry =>
            {
                var described = new JObject
                {
                    ["type"] = entry.WireType,
                    ["params"] = new JArray(entry.ParamKeys.OrderBy(k => k, StringComparer.Ordinal)),
                    ["pending"] = entry.Pending,
                };
                if (entry.MaxCommands > 0) described["maxCommands"] = entry.MaxCommands;
                return described;
            });
            return new JArray(entries);
        }
    }
}
