using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The add / remove / embed jobs: kept across a domain reload (a package change usually causes one) as JSON, and a job
    /// that was running at the reload is settled from what is installed afterwards.
    /// </summary>
    internal sealed class PackageJobStore
    {
        public const int MaxKept = 10;
        public const long ReloadTimeoutMs = 120000;
        private readonly Dictionary<string, PackageJob> jobs = new Dictionary<string, PackageJob>();

        public PackageJob Start(string operation, string package, long nowMs)
        {
            var job = new PackageJob
            {
                JobId = Guid.NewGuid().ToString("N"),
                Operation = operation,
                Package = package,
                StartedUnixMs = nowMs,
                LastUpdateUnixMs = nowMs,
            };
            jobs[job.JobId] = job;
            return job;
        }

        public PackageJob Get(string jobId) => !string.IsNullOrWhiteSpace(jobId) && jobs.TryGetValue(jobId, out var job) ? job : null;

        public PackageJob Latest() => jobs.Values.OrderByDescending(job => job.StartedUnixMs).FirstOrDefault();

        public void Complete(string jobId, string error, string name, string version, long nowMs)
        {
            var job = Get(jobId);
            if (job == null) return;
            job.Status = error == null ? PackageJob.Succeeded : PackageJob.Failed;
            job.FinishedUnixMs = nowMs;
            job.LastUpdateUnixMs = nowMs;
            job.Error = error;
            job.ResultName = name;
            job.ResultVersion = version;
        }

        /// <summary>Settles a running job from the installed packages when the Package Manager's own request is gone (after a reload).</summary>
        public static void Recover(PackageJob job, IReadOnlyList<PackageSummary> installed, long nowMs)
        {
            if (job.Status != PackageJob.Running) return;
            var name = PackageIdentifiers.NameOf(job.Package);
            var info = installed.FirstOrDefault(package => string.Equals(package.Name, name, StringComparison.OrdinalIgnoreCase));
            if (info == null && PackageIdentifiers.IsSourceLocation(job.Package))
            {
                info = installed.FirstOrDefault(package => (package.Source == "Git" || package.Source == "Local")
                    && ((package.PackageId?.Contains(job.Package) ?? false) || (package.ResolvedPath?.Contains(job.Package) ?? false)));
            }
            var timedOut = nowMs - job.StartedUnixMs > ReloadTimeoutMs;
            if (job.Operation == "remove")
            {
                if (info == null) Settle(job, nowMs, null, null, null);
                else if (timedOut) Settle(job, nowMs, "Package removal timed out after domain reload.", null, null);
            }
            else if (info != null)
            {
                Settle(job, nowMs, null, info.Name, info.Version);
            }
            else if (timedOut)
            {
                Settle(job, nowMs, $"Package {job.Operation} timed out after domain reload.", null, null);
            }
        }

        public string ToJson()
        {
            var kept = jobs.Values.OrderByDescending(job => job.LastUpdateUnixMs).Take(MaxKept);
            return new JObject { ["jobs"] = new JArray(kept.Select(Describe)) }.ToString(Newtonsoft.Json.Formatting.None);
        }

        public static PackageJobStore FromJson(string json)
        {
            var store = new PackageJobStore();
            if (string.IsNullOrWhiteSpace(json)) return store;
            try
            {
                foreach (var entry in (JObject.Parse(json)["jobs"] as JArray) ?? new JArray())
                {
                    var id = (string)entry["job_id"];
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    store.jobs[id] = new PackageJob
                    {
                        JobId = id,
                        Status = (string)entry["status"] ?? PackageJob.Running,
                        Operation = (string)entry["operation"],
                        Package = (string)entry["package_"],
                        StartedUnixMs = (long?)entry["started_unix_ms"] ?? 0,
                        FinishedUnixMs = (long?)entry["finished_unix_ms"],
                        LastUpdateUnixMs = (long?)entry["last_update_unix_ms"] ?? 0,
                        Error = (string)entry["error"],
                        ResultVersion = (string)entry["result_version"],
                        ResultName = (string)entry["result_name"],
                    };
                }
            }
            catch (Exception)
            {
                return new PackageJobStore();
            }
            return store;
        }

        /// <summary>The job as `status` replies show it (and as it is stored).</summary>
        public static JObject Describe(PackageJob job) => new JObject
        {
            ["job_id"] = job.JobId,
            ["status"] = job.Status,
            ["operation"] = job.Operation,
            ["package_"] = job.Package,
            ["started_unix_ms"] = job.StartedUnixMs,
            ["finished_unix_ms"] = job.FinishedUnixMs.HasValue ? new JValue(job.FinishedUnixMs.Value) : JValue.CreateNull(),
            ["last_update_unix_ms"] = job.LastUpdateUnixMs,
            ["error"] = job.Error == null ? JValue.CreateNull() : new JValue(job.Error),
            ["result_version"] = job.ResultVersion == null ? JValue.CreateNull() : new JValue(job.ResultVersion),
            ["result_name"] = job.ResultName == null ? JValue.CreateNull() : new JValue(job.ResultName),
        };

        private static void Settle(PackageJob job, long nowMs, string error, string name, string version)
        {
            job.Status = error == null ? PackageJob.Succeeded : PackageJob.Failed;
            job.FinishedUnixMs = nowMs;
            job.LastUpdateUnixMs = nowMs;
            job.Error = error;
            job.ResultName = name;
            job.ResultVersion = version;
        }
    }
}
