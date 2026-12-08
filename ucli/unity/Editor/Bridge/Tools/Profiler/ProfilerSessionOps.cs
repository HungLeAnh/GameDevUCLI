using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine.Profiling;
using UProfiler = UnityEngine.Profiling.Profiler;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`prof profiler-start|profiler-stop|profiler-status|profiler-set-areas`: the Editor's profiler session.</summary>
    internal static class ProfilerSessionOps
    {
        private static readonly string[] AreaNames = Enum.GetNames(typeof(ProfilerArea));

        /// <summary>`log_file` (record to this file; its folder must exist), `enable_callstacks`.</summary>
        public static UcliToolResult Start(JObject p)
        {
            var logFile = ParamReader.TextOf(p, "log_file");
            if (!string.IsNullOrEmpty(logFile))
            {
                var folder = Path.GetDirectoryName(logFile);
                if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder)) return UcliToolResult.Fail($"Log file directory does not exist: {folder}");
            }
            UProfiler.enabled = true;
            if (!string.IsNullOrEmpty(logFile))
            {
                UProfiler.logFile = logFile;
                UProfiler.enableBinaryLog = true;
            }
            if (ParamReader.LenientBoolValue(ParamReader.Token(p, "enable_callstacks")) == true) UProfiler.enableAllocationCallstacks = true;
            var data = Session();
            return UcliToolResult.Ok(data, "Profiler started.");
        }

        public static UcliToolResult Stop(JObject p)
        {
            var previous = UProfiler.enableBinaryLog ? UProfiler.logFile : null;
            UProfiler.enableBinaryLog = false;
            UProfiler.enableAllocationCallstacks = false;
            UProfiler.enabled = false;
            return UcliToolResult.Ok(new JObject { ["enabled"] = false, ["previous_log_file"] = previous }, "Profiler stopped.");
        }

        public static UcliToolResult Status(JObject p)
        {
            var data = Session();
            var areas = new JObject();
            foreach (var name in AreaNames) areas[name] = UProfiler.GetAreaEnabled((ProfilerArea)Enum.Parse(typeof(ProfilerArea), name));
            data["areas"] = areas;
            return UcliToolResult.Ok(data, "Profiler status.");
        }

        /// <summary>`areas` = `{AreaName: true|false}`; the values must be JSON booleans.</summary>
        public static UcliToolResult SetAreas(JObject p)
        {
            if (!(ParamReader.Structured(p, "areas") is JObject areas)) return UcliToolResult.Fail($"'areas' parameter required. Valid areas: {string.Join(", ", AreaNames)}");
            var updated = new JObject();
            foreach (var entry in areas.Properties())
            {
                if (!ParamReader.TryEnumValue(entry.Name, out ProfilerArea area) || int.TryParse(entry.Name, out _))
                {
                    return UcliToolResult.Fail($"Unknown area '{entry.Name}'. Valid: {string.Join(", ", AreaNames)}");
                }
                if (entry.Value.Type != JTokenType.Boolean)
                {
                    return UcliToolResult.Fail($"Area '{entry.Name}' value must be a boolean (true/false), got: {entry.Value}");
                }
                UProfiler.SetAreaEnabled(area, (bool)entry.Value);
                updated[entry.Name] = (bool)entry.Value;
            }
            return UcliToolResult.Ok(new JObject { ["areas"] = updated }, $"Updated {updated.Count} profiler area(s).");
        }

        private static JObject Session() => new JObject
        {
            ["enabled"] = UProfiler.enabled,
            ["recording"] = UProfiler.enableBinaryLog,
            ["log_file"] = UProfiler.enableBinaryLog ? UProfiler.logFile : null,
            ["allocation_callstacks"] = UProfiler.enableAllocationCallstacks,
        };
    }
}
