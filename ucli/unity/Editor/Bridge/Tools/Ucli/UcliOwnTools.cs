using System;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The wire types of ucli's own tools: the reflect ops, `reflect` type lookup, console, missing, asset and prefab
    /// readers. The first group runs the existing Ops (which dispatch on an `action`; the wire type already says which
    /// one, so it is added here); the rest are the Ops written for the bridge.
    /// </summary>
    internal static class UcliOwnTools
    {
        public const string ConsoleRead = "console.read";

        public static void Register(BridgeToolTable table)
        {
            RegisterReflectOps(table);
            RegisterTypeLookup(table);
            RegisterConsole(table);
            RegisterAssetsAndPrefabs(table);
            table.Register("missing", UcliMissingOps.Run, "scope", "path", "limit");
        }

        private static void RegisterReflectOps(BridgeToolTable table)
        {
            table.Register("get", Acting(UcliReflectToolOps.Run, "get"), "expr");
            table.Register("set", Acting(UcliReflectToolOps.Run, "set"), "expr", "value");
            table.Register("invoke", Acting(UcliReflectToolOps.Run, "invoke"), "expr");
            table.Register("dump", Acting(UcliReflectToolOps.Run, "dump"), "expr", "depth");
            table.Register("find", Acting(UcliReflectToolOps.Run, "find"), "expr", "limit");
        }

        private static void RegisterTypeLookup(BridgeToolTable table)
        {
            table.Register("reflect.search", ReflectTypeOps.Search, "query", "scope");
            table.Register("reflect.get-type", ReflectTypeOps.GetType, "class_name");
            table.Register("reflect.get-member", ReflectTypeOps.GetMember, "class_name", "member_name");
        }

        private static void RegisterConsole(BridgeToolTable table)
        {
            foreach (var type in new[] { "console", "console.errors", "console.log", "console.all" })
                table.Register(type, ConsoleReadOps.Read, "types", "format", "filterText", "count");
            table.Register("console.clear", _ => ConsoleReadOps.Clear());
            table.Register(ConsoleRead, Acting(UcliConsoleOps.Run, "read"), "from", "types", "grep", "limit");
        }

        private static void RegisterAssetsAndPrefabs(BridgeToolTable table)
        {
            table.Register("asset.deps", Acting(UcliAssetsOps.Run, "deps"), "path", "recursive", "limit");
            table.Register("asset.refs", Acting(UcliAssetsOps.Run, "refs"), "path", "in", "limit");
            table.Register("asset.components", AssetComponentsOps.Run, "path");
            table.Register("prefab.overrides", Acting(UcliPrefabOps.Run, "overrides"), "path", "limit");
            table.Register("prefab.apply", Acting(UcliPrefabOps.Run, "apply"), "path", "limit");
            table.Register("prefab.revert", Acting(UcliPrefabOps.Run, "revert"), "path", "limit");
            table.Register("prefab.hierarchy", PrefabHierarchyOps.Run, "prefabPath");
        }

        /// <summary>The Ops' own dispatch key is `action`; the caller's params are copied, never changed.</summary>
        private static BridgeToolTable.Handler Acting(Func<JObject, UcliToolResult> ops, string action)
        {
            return parameters =>
            {
                var withAction = parameters == null ? new JObject() : (JObject)parameters.DeepClone();
                withAction["action"] = action;
                return ops(withAction);
            };
        }
    }
}
