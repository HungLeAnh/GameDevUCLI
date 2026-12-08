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
            var job = new PackageJob(Guid.NewGuid().ToString("N"), operation, package, nowMs);
            jobs[job.JobId] = job;
            return job;
        }

        public PackageJob Get(string jobId) => !string.IsNullOrWhiteSpace(jobId) && jobs.TryGetValue(jobId, out var job) ? job : null;

        public PackageJob Latest() => jobs.Values.OrderByDescending(job => job.StartedUnixMs).FirstOrDefault();

        public void Complete(string jobId, string error, string name, string version, long nowMs)
        {
            var job = Get(jobId);
            job?.Settle(error, name, version, nowMs);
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
                if (info == null) job.Settle(null, null, null, nowMs);
                else if (timedOut) job.Settle("Package removal timed out after domain reload.", null, null, nowMs);
            }
            else if (info != null)
            {
                job.Settle(null, info.Name, info.Version, nowMs);
            }
            else if (timedOut)
            {
                job.Settle($"Package {job.Operation} timed out after domain reload.", null, null, nowMs);
            }
        }

        public string ToJson()
        {
            var kept = jobs.Values.OrderByDescending(job => job.LastUpdateUnixMs).Take(MaxKept);
            return new JObject { ["jobs"] = new JArray(kept.Select(job => job.ToRecord())) }.ToString(Newtonsoft.Json.Formatting.None);
        }

        public static PackageJobStore FromJson(string json)
        {
            var store = new PackageJobStore();
            if (string.IsNullOrWhiteSpace(json)) return store;
            try
            {
                foreach (var entry in (JObject.Parse(json)["jobs"] as JArray) ?? new JArray())
                {
                    var job = PackageJob.FromRecord(entry);
                    if (job != null) store.jobs[job.JobId] = job;
                }
            }
            catch (Exception)
            {
                return new PackageJobStore();
            }
            return store;
        }
    }
}
