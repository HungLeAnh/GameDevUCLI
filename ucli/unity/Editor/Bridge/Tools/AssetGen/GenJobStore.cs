using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The `gen` jobs of this Editor session. Kept across a domain reload as JSON (so `status` still answers), but a job
    /// that was not final at the reload cannot go on (its key and provider call are gone): it comes back failed. Cancel
    /// marks the job and fires its cancellation token; the runner that owns the job settles it.
    /// </summary>
    internal sealed class GenJobStore
    {
        public const int MaxKept = 50;
        public const string SessionKey = "Ucli.Gen.Jobs";
        public const string InterruptedError = "Interrupted by an editor reload; please retry.";

        private static GenJobStore _session;

        private readonly Dictionary<string, GenJob> _jobs = new Dictionary<string, GenJob>();
        private readonly List<string> _order = new List<string>();
        private readonly Dictionary<string, CancellationTokenSource> _cancellations = new Dictionary<string, CancellationTokenSource>();
        private readonly Action<string> _save;

        public GenJobStore(Action<string> save = null)
        {
            _save = save;
        }

        /// <summary>The Editor's store, read back from SessionState after a domain reload.</summary>
        public static GenJobStore Session
        {
            get => _session ?? (_session = FromJson(SessionState.GetString(SessionKey, string.Empty),
                json => SessionState.SetString(SessionKey, json)));
            set => _session = value; // tests swap in a store without persistence and null it afterwards
        }

        public GenJob Start(string kind, string provider)
        {
            var job = new GenJob { JobId = Guid.NewGuid().ToString("N"), Kind = kind, Provider = provider, State = GenJobState.Queued };
            _jobs[job.JobId] = job;
            _order.Add(job.JobId);
            _cancellations[job.JobId] = new CancellationTokenSource();
            Prune();
            Save();
            return job;
        }

        public GenJob Get(string jobId) => !string.IsNullOrWhiteSpace(jobId) && _jobs.TryGetValue(jobId, out var job) ? job : null;

        /// <summary>The token a job's provider calls watch; canceled by <see cref="RequestCancel"/>.</summary>
        public CancellationToken TokenFor(string jobId) =>
            jobId != null && _cancellations.TryGetValue(jobId, out var source) ? source.Token : CancellationToken.None;

        /// <summary>
        /// Asks a job to stop: false for an unknown or final job. A job still queued is canceled at once; a running one
        /// is marked and its token fires, and its runner settles it.
        /// </summary>
        public bool RequestCancel(string jobId)
        {
            var job = Get(jobId);
            if (job == null || job.IsFinal) return false;
            job.CancelRequested = true;
            if (_cancellations.TryGetValue(job.JobId, out var source))
            {
                try { source.Cancel(); } catch (ObjectDisposedException) { /* already settled */ }
            }
            if (job.State == GenJobState.Queued) Settle(job, GenJobState.Canceled, null);
            else Save();
            return true;
        }

        /// <summary>Moves a job on (state and progress) and persists it.</summary>
        public void Update(GenJob job, GenJobState state, float progress)
        {
            if (job == null || job.IsFinal) return;
            job.State = state;
            job.Progress = Math.Max(0f, Math.Min(1f, progress));
            Save();
        }

        /// <summary>Ends a job: done (with its asset), failed (with its error) or canceled.</summary>
        public void Settle(GenJob job, GenJobState state, string error, string assetPath = null, string assetGuid = null)
        {
            if (job == null || job.IsFinal) return;
            job.State = state;
            job.Error = state == GenJobState.Failed ? (string.IsNullOrEmpty(error) ? "Generation failed." : error) : null;
            if (state == GenJobState.Done)
            {
                job.Progress = 1f;
                job.AssetPath = assetPath;
                job.AssetGuid = assetGuid;
            }
            if (_cancellations.TryGetValue(job.JobId, out var source))
            {
                _cancellations.Remove(job.JobId);
                source.Dispose();
            }
            Save();
        }

        public string ToJson()
        {
            var jobs = new JArray();
            foreach (var id in _order) jobs.Add(Describe(_jobs[id]));
            return new JObject { ["jobs"] = jobs }.ToString(Newtonsoft.Json.Formatting.None);
        }

        /// <summary>A store read back from <see cref="ToJson"/>: jobs that were not final come back failed (interrupted).</summary>
        public static GenJobStore FromJson(string json, Action<string> save = null)
        {
            var store = new GenJobStore(save);
            if (string.IsNullOrWhiteSpace(json)) return store;
            try
            {
                foreach (var entry in (JObject.Parse(json)["jobs"] as JArray) ?? new JArray())
                {
                    var id = (string)entry["job_id"];
                    if (string.IsNullOrWhiteSpace(id) || store._jobs.ContainsKey(id)) continue;
                    var job = new GenJob
                    {
                        JobId = id,
                        Kind = (string)entry["kind"],
                        Provider = (string)entry["provider"],
                        State = Enum.TryParse((string)entry["state"], true, out GenJobState state) ? state : GenJobState.Failed,
                        Progress = (float?)entry["progress"] ?? 0f,
                        AssetPath = (string)entry["asset_path"],
                        AssetGuid = (string)entry["asset_guid"],
                        Error = (string)entry["error"],
                    };
                    if (!job.IsFinal)
                    {
                        job.State = GenJobState.Failed;
                        job.Error = InterruptedError;
                    }
                    store._jobs[id] = job;
                    store._order.Add(id);
                }
            }
            catch (Exception)
            {
                return new GenJobStore(save);
            }
            return store;
        }

        private static JObject Describe(GenJob job) => new JObject
        {
            ["job_id"] = job.JobId,
            ["kind"] = job.Kind,
            ["provider"] = job.Provider,
            ["state"] = job.StateName,
            ["progress"] = job.Progress,
            ["asset_path"] = job.AssetPath,
            ["asset_guid"] = job.AssetGuid,
            ["error"] = job.Error,
        };

        /// <summary>Drops the oldest final jobs beyond <see cref="MaxKept"/>; a job still running is never dropped.</summary>
        private void Prune()
        {
            if (_order.Count <= MaxKept) return;
            foreach (var id in _order.Where(id => _jobs[id].IsFinal).Take(_order.Count - MaxKept).ToList())
            {
                _order.Remove(id);
                _jobs.Remove(id);
            }
        }

        private void Save() => _save?.Invoke(ToJson());
    }
}
