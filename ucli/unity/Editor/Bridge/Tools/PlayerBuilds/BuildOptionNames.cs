using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `options` names of `build run` / `build batch` and the BuildOptions flags they set.</summary>
    internal static class BuildOptionNames
    {
        public static BuildOptions Parse(string[] names, bool development)
        {
            var options = development ? BuildOptions.Development : BuildOptions.None;
            if (names == null) return options;
            foreach (var name in names)
            {
                switch (name.ToLowerInvariant())
                {
                    case "clean_build": options |= BuildOptions.CleanBuildCache; break;
                    case "auto_run": options |= BuildOptions.AutoRunPlayer; break;
                    case "deep_profiling": options |= BuildOptions.EnableDeepProfilingSupport; break;
                    case "compress_lz4": options |= BuildOptions.CompressWithLz4; break;
                    case "strict_mode": options |= BuildOptions.StrictMode; break;
                    case "detailed_report": options |= BuildOptions.DetailedBuildReport; break;
                    case "allow_debugging": options |= BuildOptions.AllowDebugging; break;
                    case "connect_profiler": options |= BuildOptions.ConnectWithProfiler; break;
                    case "scripts_only": options |= BuildOptions.BuildScriptsOnly; break;
                    case "show_player": options |= BuildOptions.ShowBuiltPlayer; break;
                    case "include_tests": options |= BuildOptions.IncludeTestAssemblies; break;
                }
            }
            return options;
        }
    }
}
