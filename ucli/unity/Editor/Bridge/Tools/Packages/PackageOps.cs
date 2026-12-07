using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `pkg *`: installed packages and registries. add / remove / embed run as jobs (`pkg.status` polls them); list and
    /// search wait for the Package Manager the same way when it is not instant.
    /// </summary>
    internal static class PackageOps
    {
        public const string StatusType = "pkg.status";
        public const double JobIntervalS = 3.0;
        public const double QueryIntervalS = 1.0;
        public const int DescriptionLimit = 200;
        private const string SessionKey = "Ucli.PackageJobsV1";
        private static readonly Dictionary<string, IPackageRequest> Requests = new Dictionary<string, IPackageRequest>();
        private static readonly Dictionary<string, IPackageRequest> Queries = new Dictionary<string, IPackageRequest>();
        private static readonly Dictionary<string, string> QueryKinds = new Dictionary<string, string>();
        private static IPackageBackend backend = new UnityPackageBackend();
        private static Func<long> clock = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        private static PackageJobStore jobs;
        private static bool watching;

        /// <summary>Test seam: a backend and clock of the test's own, and an empty job list.</summary>
        internal static void Use(IPackageBackend replacement, Func<long> now)
        {
            backend = replacement;
            clock = now ?? clock;
            jobs = new PackageJobStore();
            Requests.Clear();
            Queries.Clear();
            QueryKinds.Clear();
        }

        /// <summary>Puts the real backend back after a test.</summary>
        internal static void UseUnity()
        {
            backend = new UnityPackageBackend();
            clock = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            jobs = null;
            Requests.Clear();
            Queries.Clear();
            QueryKinds.Clear();
        }

        public static UcliToolResult Add(JObject p)
        {
            var package = ParamReader.TextOf(p, "package");
            if (string.IsNullOrEmpty(package)) return UcliToolResult.Fail("'package' parameter is required for add_package.");
            if (!PackageIdentifiers.TryNormalize(package, out var normalised, out var warning, out var error)) return UcliToolResult.Fail(error);
            try
            {
                var request = backend.Add(normalised);
                var job = Store().Start("add", normalised, clock());
                Track(job, request);
                var message = $"Package installation started for '{normalised}'. Use status action to check progress.";
                if (warning != null) message = $"WARNING: {warning}\n{message}";
                return UcliToolResult.Pending(job.JobId, StatusType, JobIntervalS, Started(job, warning), message);
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to start package installation: {ex.Message}");
            }
        }

        public static UcliToolResult Remove(JObject p)
        {
            var package = ParamReader.TextOf(p, "package");
            if (string.IsNullOrEmpty(package)) return UcliToolResult.Fail("'package' parameter is required for remove_package.");
            if (ParamReader.FlagOf(p, "force") != true)
            {
                string[] dependents;
                try
                {
                    var name = PackageIdentifiers.NameOf(package);
                    dependents = backend.Registered()
                        .Where(info => info.Dependencies.Any(dependency => string.Equals(dependency.Key, name, StringComparison.OrdinalIgnoreCase)))
                        .Select(info => info.Name).ToArray();
                }
                catch (Exception)
                {
                    return UcliToolResult.Fail($"Cannot remove '{package}': failed to look up dependent packages. Set force=true to remove anyway.");
                }
                if (dependents.Length > 0)
                {
                    return UcliToolResult.Fail($"Cannot remove '{package}': {dependents.Length} installed package(s) depend on it: {string.Join(", ", dependents)}. Set force=true to remove anyway.");
                }
            }
            try
            {
                var request = backend.Remove(package);
                var job = Store().Start("remove", package, clock());
                Track(job, request);
                return UcliToolResult.Pending(job.JobId, StatusType, JobIntervalS, Started(job, null), $"Package removal started for '{package}'. Use status action to check progress.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to start package removal: {ex.Message}");
            }
        }

        public static UcliToolResult Embed(JObject p)
        {
            var package = ParamReader.TextOf(p, "package");
            if (string.IsNullOrEmpty(package)) return UcliToolResult.Fail("'package' parameter is required for embed_package.");
            try
            {
                var request = backend.Embed(package);
                var job = Store().Start("embed", package, clock());
                Track(job, request);
                return UcliToolResult.Pending(job.JobId, StatusType, JobIntervalS, Started(job, null), $"Embedding package '{package}'. Use status action to check progress.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to embed package: {ex.Message}");
            }
        }

        /// <summary>`job_id` (or the latest job when absent) -> the job; still pending while it runs. Also answers a list or search job.</summary>
        public static UcliToolResult Status(JObject p)
        {
            var jobId = ParamReader.TextOf(p, "job_id");
            if (!string.IsNullOrEmpty(jobId) && Queries.TryGetValue(jobId, out var query)) return Finish(jobId, query);
            var store = Store();
            var job = string.IsNullOrEmpty(jobId) ? store.Latest() : store.Get(jobId);
            if (job == null) return string.IsNullOrEmpty(jobId) ? UcliToolResult.Ok(null, "No package jobs found.") : UcliToolResult.Fail($"No job found with ID '{jobId}'.");
            if (job.Status == PackageJob.Running)
            {
                if (Requests.TryGetValue(job.JobId, out var request))
                {
                    if (request.IsCompleted) Settle(job.JobId, request);
                }
                else
                {
                    PackageJobStore.Recover(job, backend.Registered(), clock());
                    Save();
                }
            }
            var data = PackageJobStore.Describe(job);
            switch (job.Status)
            {
                case PackageJob.Running:
                    return UcliToolResult.Pending(job.JobId, StatusType, JobIntervalS, data, $"Job {job.JobId} is still running ({job.Operation} '{job.Package}').");
                case PackageJob.Succeeded:
                    return UcliToolResult.Ok(data, $"Job {job.JobId} succeeded ({job.Operation} '{job.Package}').");
                default:
                    return UcliToolResult.Ok(data, $"Job {job.JobId} failed ({job.Operation} '{job.Package}'): {job.Error}");
            }
        }

        public static UcliToolResult List(JObject p)
        {
            try
            {
                return Query("list_packages", backend.List(), "Listing installed packages...", null);
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to list packages: {ex.Message}");
            }
        }

        public static UcliToolResult Search(JObject p)
        {
            var query = ParamReader.TextOf(p, "query");
            if (string.IsNullOrEmpty(query)) return UcliToolResult.Fail("'query' parameter is required for search_packages.");
            try
            {
                return Query("search_packages", backend.Search(query), $"Searching packages for '{query}'...", query);
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to search packages: {ex.Message}");
            }
        }

        public static UcliToolResult Info(JObject p)
        {
            var package = ParamReader.TextOf(p, "package");
            if (string.IsNullOrEmpty(package)) return UcliToolResult.Fail("'package' parameter is required for get_package_info.");
            try
            {
                var info = backend.Registered().FirstOrDefault(entry => string.Equals(entry.Name, package, StringComparison.OrdinalIgnoreCase));
                if (info == null) return UcliToolResult.Fail($"Package '{package}' is not installed.");
                var dependencies = new JArray(info.Dependencies.Select(entry => new JObject { ["name"] = entry.Key, ["version"] = entry.Value }));
                return UcliToolResult.Ok(new JObject
                {
                    ["name"] = info.Name,
                    ["version"] = info.Version,
                    ["display_name"] = info.DisplayName,
                    ["description"] = info.Description,
                    ["source"] = info.Source,
                    ["resolved_path"] = info.ResolvedPath,
                    ["author"] = info.Author,
                    ["dependencies"] = dependencies,
                    ["dependency_count"] = dependencies.Count,
                }, $"Package '{info.DisplayName}' ({info.Name}@{info.Version}).");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to get package info: {ex.Message}");
            }
        }

        public static UcliToolResult Registries(JObject p)
        {
            try
            {
                if (!File.Exists(backend.ManifestPath)) return UcliToolResult.Fail(PackageRegistries.ManifestMissing);
                var registries = PackageRegistries.List(backend.ManifestPath);
                return UcliToolResult.Ok(new JObject { ["registries"] = registries, ["count"] = registries.Count },
                    $"Found {registries.Count} scoped {(registries.Count == 1 ? "registry" : "registries")}.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to read registries: {ex.Message}");
            }
        }

        public static UcliToolResult AddRegistry(JObject p)
        {
            var name = ParamReader.TextOf(p, "name");
            if (string.IsNullOrEmpty(name)) return UcliToolResult.Fail("'name' parameter is required for add_registry.");
            var url = ParamReader.TextOf(p, "url");
            if (string.IsNullOrEmpty(url)) return UcliToolResult.Fail("'url' parameter is required for add_registry.");
            var scopes = ParamReader.Strings(p, "scopes");
            if (scopes == null || scopes.Length == 0) return UcliToolResult.Fail("'scopes' parameter is required (array of scope strings).");
            try
            {
                if (!File.Exists(backend.ManifestPath)) return UcliToolResult.Fail(PackageRegistries.ManifestMissing);
                var error = PackageRegistries.Add(backend.ManifestPath, name, url, scopes);
                if (error != null) return UcliToolResult.Fail(error);
                backend.Resolve();
                return UcliToolResult.Ok(new JObject { ["name"] = name, ["url"] = url, ["scopes"] = new JArray(scopes) }, $"Added scoped registry '{name}'.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to add registry: {ex.Message}");
            }
        }

        public static UcliToolResult RemoveRegistry(JObject p)
        {
            var name = ParamReader.TextOf(p, "name");
            var url = ParamReader.TextOf(p, "url");
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(url)) return UcliToolResult.Fail("Either 'name' or 'url' parameter is required for remove_registry.");
            try
            {
                if (!File.Exists(backend.ManifestPath)) return UcliToolResult.Fail(PackageRegistries.ManifestMissing);
                var removed = PackageRegistries.Remove(backend.ManifestPath, name, url, out var error);
                if (removed == null) return UcliToolResult.Fail(error);
                backend.Resolve();
                return UcliToolResult.Ok(null, $"Removed scoped registry '{removed}'.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to remove registry: {ex.Message}");
            }
        }

        public static UcliToolResult Resolve(JObject p)
        {
            try
            {
                backend.Resolve();
                return UcliToolResult.Ok(null, "Package resolution triggered. Unity will re-resolve all packages.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to trigger package resolution: {ex.Message}");
            }
        }

        private static UcliToolResult Query(string kind, IPackageRequest request, string waiting, string query)
        {
            var jobId = Guid.NewGuid().ToString("N");
            Queries[jobId] = request;
            QueryKinds[jobId] = kind;
            if (request.IsCompleted) return Finish(jobId, request);
            var data = new JObject { ["job_id"] = jobId, ["operation"] = kind };
            if (query != null) data["query"] = query;
            return UcliToolResult.Pending(jobId, StatusType, QueryIntervalS, data, waiting);
        }

        private static UcliToolResult Finish(string jobId, IPackageRequest request)
        {
            var kind = QueryKinds.TryGetValue(jobId, out var known) ? known : "list_packages";
            var searching = kind == "search_packages";
            if (!request.IsCompleted)
            {
                return UcliToolResult.Pending(jobId, StatusType, QueryIntervalS, new JObject { ["job_id"] = jobId, ["operation"] = kind },
                    searching ? "Searching packages..." : "Listing installed packages...");
            }
            Queries.Remove(jobId);
            QueryKinds.Remove(jobId);
            if (request.Error != null) return UcliToolResult.Fail(searching ? $"Package search failed: {request.Error}" : $"Failed to list packages: {request.Error}");
            var packages = new JArray(request.Items.Select(info => searching
                ? new JObject { ["name"] = info.Name, ["version"] = info.Version, ["display_name"] = info.DisplayName, ["description"] = Truncate(info.Description) }
                : new JObject { ["name"] = info.Name, ["version"] = info.Version, ["display_name"] = info.DisplayName, ["source"] = info.Source }));
            return UcliToolResult.Ok(new JObject { ["packages"] = packages, ["count"] = packages.Count },
                searching ? $"Found {packages.Count} matching package(s)." : $"Found {packages.Count} installed package(s).");
        }

        private static string Truncate(string text) =>
            string.IsNullOrEmpty(text) || text.Length <= DescriptionLimit ? text : text.Substring(0, DescriptionLimit) + "...";

        private static JObject Started(PackageJob job, string warning) => new JObject
        {
            ["job_id"] = job.JobId,
            ["operation"] = job.Operation,
            ["package_"] = job.Package,
            ["warning"] = warning == null ? JValue.CreateNull() : new JValue(warning),
        };

        private static PackageJobStore Store()
        {
            if (jobs != null) return jobs;
            jobs = PackageJobStore.FromJson(SessionState.GetString(SessionKey, string.Empty));
            return jobs;
        }

        private static void Save() => SessionState.SetString(SessionKey, Store().ToJson());

        private static void Track(PackageJob job, IPackageRequest request)
        {
            Requests[job.JobId] = request;
            Save();
            if (watching) return;
            watching = true;
            EditorApplication.update += Watch;
        }

        private static void Watch()
        {
            foreach (var id in Requests.Keys.ToList())
            {
                if (Requests[id].IsCompleted) Settle(id, Requests[id]);
            }
            if (Requests.Count > 0) return;
            EditorApplication.update -= Watch;
            watching = false;
        }

        private static void Settle(string jobId, IPackageRequest request)
        {
            Requests.Remove(jobId);
            Store().Complete(jobId, request.Error, request.ResultName, request.ResultVersion, clock());
            Save();
        }
    }
}
