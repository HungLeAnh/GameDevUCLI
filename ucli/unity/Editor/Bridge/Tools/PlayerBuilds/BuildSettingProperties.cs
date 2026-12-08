using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Build;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The player settings `build settings` reads and writes by name. Each name has a reader that gives the value as text
    /// and a writer that gives back an error text, or null once the value is set.
    /// </summary>
    internal static class BuildSettingProperties
    {
        public const string Valid = "product_name, company_name, version, bundle_id, scripting_backend, defines, architecture";

        private const string Architecture = "architecture";

        /// <summary>PlayerSettings' architecture numbers, by index; anything else reads as `unknown`.</summary>
        private static readonly string[] ArchitectureNames = { "x86_64", "arm64", "universal" };

        private static readonly Dictionary<string, Func<NamedBuildTarget, string>> Readers =
            new Dictionary<string, Func<NamedBuildTarget, string>>
            {
                ["product_name"] = target => PlayerSettings.productName,
                ["company_name"] = target => PlayerSettings.companyName,
                ["version"] = target => PlayerSettings.bundleVersion,
                ["bundle_id"] = target => PlayerSettings.GetApplicationIdentifier(target),
                ["scripting_backend"] = target =>
                    PlayerSettings.GetScriptingBackend(target) == ScriptingImplementation.IL2CPP ? "il2cpp" : "mono",
                ["defines"] = target => PlayerSettings.GetScriptingDefineSymbols(target),
                [Architecture] = target => ArchitectureName(PlayerSettings.GetArchitecture(target)),
            };

        private static readonly Dictionary<string, Func<NamedBuildTarget, string, string>> Writers =
            new Dictionary<string, Func<NamedBuildTarget, string, string>>
            {
                ["product_name"] = (target, text) => Done(() => PlayerSettings.productName = text),
                ["company_name"] = (target, text) => Done(() => PlayerSettings.companyName = text),
                ["version"] = (target, text) => Done(() => PlayerSettings.bundleVersion = text),
                ["bundle_id"] = (target, text) => Done(() => PlayerSettings.SetApplicationIdentifier(target, text)),
                ["scripting_backend"] = (target, text) =>
                    SetBackend(target, text, $"Unknown scripting_backend '{text}'. Valid: mono, il2cpp"),
                ["defines"] = (target, text) => Done(() => PlayerSettings.SetScriptingDefineSymbols(target, text)),
                [Architecture] = WriteArchitecture,
            };

        /// <summary>`{property, value}` (architecture adds `raw`); null for an unknown property.</summary>
        public static JObject Read(string property, NamedBuildTarget target)
        {
            var key = property.ToLowerInvariant();
            if (!Readers.TryGetValue(key, out var reader)) return null;
            var data = new JObject { ["property"] = property, ["value"] = reader(target) };
            if (key == Architecture) data["raw"] = PlayerSettings.GetArchitecture(target);
            return data;
        }

        /// <summary>Null when the value was set; else the error text.</summary>
        public static string Write(string property, string value, NamedBuildTarget target)
        {
            if (!Writers.TryGetValue(property.ToLowerInvariant(), out var writer)) return $"Unknown property '{property}'. Valid: {Valid}";
            try
            {
                return writer(target, value);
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

        private static string WriteArchitecture(NamedBuildTarget target, string text)
        {
            var lower = text.ToLowerInvariant();
            var index = lower == "none" || lower == "default" ? 0 : Array.IndexOf(ArchitectureNames, lower);
            if (index < 0) return $"Unknown architecture '{text}'. Valid: x86_64, arm64, universal";
            PlayerSettings.SetArchitecture(target, index);
            return null;
        }

        private static string ArchitectureName(int architecture) =>
            architecture >= 0 && architecture < ArchitectureNames.Length ? ArchitectureNames[architecture] : "unknown";

        private static string Done(Action write)
        {
            write();
            return null;
        }
    }
}
