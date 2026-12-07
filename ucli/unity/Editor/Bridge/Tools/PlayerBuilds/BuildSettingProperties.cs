using System;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Build;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The player settings `build settings` reads and writes by name.</summary>
    internal static class BuildSettingProperties
    {
        public const string Valid = "product_name, company_name, version, bundle_id, scripting_backend, defines, architecture";

        /// <summary>`{property, value}` (architecture adds `raw`); null for an unknown property.</summary>
        public static JObject Read(string property, NamedBuildTarget target)
        {
            switch (property.ToLowerInvariant())
            {
                case "product_name": return Pair(property, PlayerSettings.productName);
                case "company_name": return Pair(property, PlayerSettings.companyName);
                case "version": return Pair(property, PlayerSettings.bundleVersion);
                case "bundle_id": return Pair(property, PlayerSettings.GetApplicationIdentifier(target));
                case "scripting_backend": return Pair(property, PlayerSettings.GetScriptingBackend(target) == ScriptingImplementation.IL2CPP ? "il2cpp" : "mono");
                case "defines": return Pair(property, PlayerSettings.GetScriptingDefineSymbols(target));
                case "architecture":
                    var architecture = PlayerSettings.GetArchitecture(target);
                    var name = architecture == 0 ? "x86_64" : architecture == 1 ? "arm64" : architecture == 2 ? "universal" : "unknown";
                    var data = Pair(property, name);
                    data["raw"] = architecture;
                    return data;
                default: return null;
            }
        }

        /// <summary>Null when the value was set; else the error text.</summary>
        public static string Write(string property, string value, NamedBuildTarget target)
        {
            try
            {
                switch (property.ToLowerInvariant())
                {
                    case "product_name": PlayerSettings.productName = value; return null;
                    case "company_name": PlayerSettings.companyName = value; return null;
                    case "version": PlayerSettings.bundleVersion = value; return null;
                    case "bundle_id": PlayerSettings.SetApplicationIdentifier(target, value); return null;
                    case "scripting_backend": return SetBackend(target, value, $"Unknown scripting_backend '{value}'. Valid: mono, il2cpp");
                    case "defines": PlayerSettings.SetScriptingDefineSymbols(target, value); return null;
                    case "architecture":
                        var architecture = ArchitectureOf(value);
                        if (architecture < 0) return $"Unknown architecture '{value}'. Valid: x86_64, arm64, universal";
                        PlayerSettings.SetArchitecture(target, architecture);
                        return null;
                    default: return $"Unknown property '{property}'. Valid: {Valid}";
                }
            }
            catch (Exception ex)
            {
                return $"Failed to set {property}: {ex.Message}";
            }
        }

        /// <summary>Null when the backend was set; else the error text. `il2cpp` or `mono`.</summary>
        public static string SetBackend(NamedBuildTarget target, string value, string unknownMessage)
        {
            var lower = value.ToLowerInvariant();
            if (lower != "il2cpp" && lower != "mono") return unknownMessage;
            PlayerSettings.SetScriptingBackend(target, lower == "il2cpp" ? ScriptingImplementation.IL2CPP : ScriptingImplementation.Mono2x);
            return null;
        }

        private static int ArchitectureOf(string value)
        {
            switch (value.ToLowerInvariant())
            {
                case "x86_64": case "none": case "default": return 0;
                case "arm64": return 1;
                case "universal": return 2;
                default: return -1;
            }
        }

        private static JObject Pair(string property, string value) => new JObject { ["property"] = property, ["value"] = value };
    }
}
