using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `prof memory-take-snapshot|memory-list-snapshots|memory-compare-snapshots`. A snapshot is written by Unity's
    /// MemoryProfiler API (reached by reflection: its home moved between Unity versions) and finishes later, so
    /// `memory-take-snapshot` answers a pending job the client polls on the same wire type with its job id.
    /// </summary>
    internal static class MemorySnapshotOps
    {
        public const string WireType = "prof.memory-take-snapshot";
        public const string Package = "com.unity.memoryprofiler";
        public const double PollIntervalS = 1.0;
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
        private static readonly Dictionary<string, SnapshotJob> Jobs = new Dictionary<string, SnapshotJob>();

        private static Type ProfilerType =>
            OptionalPackage.Find("Unity.Profiling.Memory.MemoryProfiler", "UnityEngine.CoreModule")
            ?? OptionalPackage.Find("UnityEngine.Profiling.Memory.Experimental.MemoryProfiler", "UnityEngine.CoreModule")
            ?? OptionalPackage.Find("Unity.MemoryProfiler.MemoryProfiler", "Unity.MemoryProfiler.Editor");

        private static Type CaptureFlagsType =>
            OptionalPackage.Find("Unity.Profiling.Memory.CaptureFlags", "UnityEngine.CoreModule")
            ?? OptionalPackage.Find("UnityEngine.Profiling.Memory.Experimental.CaptureFlags", "UnityEngine.CoreModule");

        /// <summary>`snapshot_path` (default: the temporary cache's MemoryCaptures folder), or `job_id` to poll a snapshot job.</summary>
        public static UcliToolResult Take(JObject p)
        {
            var jobId = ParamReader.TextOf(p, "job_id");
            if (!string.IsNullOrEmpty(jobId)) return Poll(jobId);
            var profiler = ProfilerType;
            if (profiler == null) return UcliToolResult.Fail($"prof needs {Package}");
            var path = ParamReader.TextOf(p, "snapshot_path");
            if (string.IsNullOrEmpty(path))
            {
                var folder = Path.Combine(Application.temporaryCachePath, "MemoryCaptures");
                Directory.CreateDirectory(folder);
                path = Path.Combine(folder, $"snapshot_{DateTime.Now:yyyyMMdd_HHmmss}.snap");
            }
            var job = new SnapshotJob("snapshot-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            Action<string, bool> finished = (written, ok) => job.Finish(written, ok);
            try
            {
                if (!TryTakeSnapshot(profiler, path, finished, out var error)) return UcliToolResult.Fail(error);
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to take snapshot: {(ex as TargetInvocationException)?.InnerException?.Message ?? ex.Message}");
            }
            Jobs[job.Id] = job;
            return job.IsDone ? Poll(job.Id) : UcliToolResult.Pending(job.Id, WireType, PollIntervalS, null, $"Taking a memory snapshot to '{path}'.");
        }

        /// <summary>`search_path` (default: the temporary cache's and the project's MemoryCaptures folders) -> the `.snap` files there.</summary>
        public static UcliToolResult List(JObject p)
        {
            var searchPath = ParamReader.TextOf(p, "search_path");
            var folders = string.IsNullOrEmpty(searchPath)
                ? new List<string> { Path.Combine(Application.temporaryCachePath, "MemoryCaptures"), Path.Combine(Application.dataPath, "..", "MemoryCaptures") }
                : new List<string> { searchPath };
            var snapshots = new JArray();
            foreach (var folder in folders.Where(Directory.Exists))
            {
                foreach (var file in Directory.GetFiles(folder, "*.snap")) snapshots.Add(Describe(new FileInfo(file)));
            }
            return UcliToolResult.Ok(new JObject { ["snapshots"] = snapshots, ["searched_dirs"] = GraphicsJson.Strings(folders) },
                $"Found {snapshots.Count} snapshot(s).");
        }

        /// <summary>`snapshot_a`, `snapshot_b`: file-level comparison (size and creation time).</summary>
        public static UcliToolResult Compare(JObject p)
        {
            var a = ParamReader.TextOf(p, "snapshot_a");
            var b = ParamReader.TextOf(p, "snapshot_b");
            if (string.IsNullOrEmpty(a)) return UcliToolResult.Fail("'snapshot_a' parameter is required.");
            if (string.IsNullOrEmpty(b)) return UcliToolResult.Fail("'snapshot_b' parameter is required.");
            if (!File.Exists(a)) return UcliToolResult.Fail($"Snapshot file not found: {a}");
            if (!File.Exists(b)) return UcliToolResult.Fail($"Snapshot file not found: {b}");
            var fileA = new FileInfo(a);
            var fileB = new FileInfo(b);
            var data = new JObject
            {
                ["snapshot_a"] = Describe(fileA),
                ["snapshot_b"] = Describe(fileB),
                ["delta"] = new JObject
                {
                    ["size_delta_bytes"] = fileB.Length - fileA.Length,
                    ["size_delta_mb"] = Mb(fileB.Length - fileA.Length),
                    ["time_delta_seconds"] = (fileB.CreationTimeUtc - fileA.CreationTimeUtc).TotalSeconds,
                },
                ["note"] = "For detailed object-level comparison, open both snapshots in the Memory Profiler window.",
            };
            return UcliToolResult.Ok(data, "Snapshot comparison (file-level metadata).");
        }

        private static UcliToolResult Poll(string jobId)
        {
            if (!Jobs.TryGetValue(jobId, out var job)) return UcliToolResult.Fail($"Unknown snapshot job '{jobId}' (it finished, or the Editor reloaded scripts).");
            if (!job.IsDone)
            {
                if (DateTime.UtcNow - job.Started <= Timeout) return UcliToolResult.Pending(job.Id, WireType, PollIntervalS, null, "Taking a memory snapshot.");
                Jobs.Remove(jobId);
                return UcliToolResult.Fail($"Snapshot timed out after {Timeout.TotalSeconds:0} seconds.");
            }
            Jobs.Remove(jobId);
            if (!job.Succeeded) return UcliToolResult.Fail($"Snapshot capture failed for path: {job.Path}");
            var file = new FileInfo(job.Path);
            var data = new JObject
            {
                ["path"] = job.Path,
                ["size_bytes"] = file.Exists ? file.Length : 0L,
                ["size_mb"] = file.Exists ? Mb(file.Length) : 0.0,
            };
            return UcliToolResult.Ok(data, "Memory snapshot captured.");
        }

        /// <summary>Calls whichever TakeSnapshot overload this Unity has: (path, done, screenshot, flags), (path, done, flags), (path, done, screenshot, uint) or (path, done).</summary>
        private static bool TryTakeSnapshot(Type profiler, string path, Action<string, bool> finished, out string error)
        {
            error = null;
            var flags = CaptureFlagsType;
            foreach (var method in profiler.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == "TakeSnapshot"))
            {
                var parameters = method.GetParameters();
                if (parameters.Length < 2 || parameters[0].ParameterType != typeof(string) || parameters[1].ParameterType != typeof(Action<string, bool>)) continue;
                object[] arguments;
                if (parameters.Length == 2) arguments = new object[] { path, finished };
                else if (parameters.Length == 3 && flags != null && parameters[2].ParameterType == flags) arguments = new object[] { path, finished, Enum.ToObject(flags, 0) };
                else if (parameters.Length == 4 && flags != null && parameters[3].ParameterType == flags) arguments = new object[] { path, finished, null, Enum.ToObject(flags, 0) };
                else if (parameters.Length == 4 && parameters[3].ParameterType == typeof(uint)) arguments = new object[] { path, finished, null, 0u };
                else continue;
                method.Invoke(null, arguments);
                return true;
            }
            error = "Could not find a TakeSnapshot method on MemoryProfiler. API may have changed.";
            return false;
        }

        private static JObject Describe(FileInfo file) => new JObject
        {
            ["path"] = file.FullName,
            ["size_bytes"] = file.Length,
            ["size_mb"] = Mb(file.Length),
            ["created"] = file.CreationTimeUtc.ToString("o"),
        };

        private static double Mb(long bytes) => Math.Round(bytes / (1024.0 * 1024.0), 2);

        private sealed class SnapshotJob
        {
            public SnapshotJob(string id)
            {
                Id = id;
                Started = DateTime.UtcNow;
            }

            public string Id { get; }
            public DateTime Started { get; }
            public bool IsDone { get; private set; }
            public bool Succeeded { get; private set; }
            public string Path { get; private set; }

            public void Finish(string path, bool succeeded)
            {
                Path = path;
                Succeeded = succeeded;
                IsDone = true;
            }
        }
    }
}
