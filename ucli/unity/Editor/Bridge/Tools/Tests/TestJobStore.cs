using System;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The test jobs of this Editor session, kept in <see cref="SessionState"/> after every change so a run that spans a
    /// domain reload (a PlayMode run, a test that recompiles) is still known to the next domain, which receives the rest
    /// of the Test Runner's callbacks and finishes the job. At most one job runs at a time; the last
    /// <see cref="KeptJobs"/> jobs are kept so `ucli test job &lt;id&gt;` can report a finished one. Main thread only.
    /// </summary>
    internal sealed class TestJobStore
    {
        public const string EditorSessionKey = "Ucli.Bridge.TestJobs";
        public const int FailureCap = 25;
        public const long StuckAfterMs = 60_000;
        public const long InitTimeoutMs = 15_000;
        public const long StaleAfterMs = 600_000;
        public const int KeptJobs = 5;
        public const string AlreadyRunning = "A Unity test run is already in progress.";
        public const string Cleared = "Cleared by `ucli test clear` (the run was abandoned)";
        public const string Stale = "Test job abandoned: the Test Runner reported nothing for 10 minutes";
        public const string NeverStarted = "Test job failed to initialize (tests did not start within timeout)";

        private static TestJobStore _editor;

        private readonly string _sessionKey;
        private readonly TestJobStoreState _state;

        /// <param name="sessionKey">SessionState key; tests use their own so the Editor's jobs are untouched.</param>
        public TestJobStore(string sessionKey)
        {
            _sessionKey = sessionKey;
            _state = Load(sessionKey);
        }

        /// <summary>The store `test.run`, `test.job` and the Test Runner callbacks share (loaded again in every domain).</summary>
        public static TestJobStore Editor => _editor ?? (_editor = new TestJobStore(EditorSessionKey));

        public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public string CurrentJobId => _state.CurrentJobId;

        public bool IsRunning => Current != null;

        private TestJob Current => _state.CurrentJobId == null ? null : _state.Jobs.FirstOrDefault(job => job.JobId == _state.CurrentJobId);

        /// <summary>A new running job; refused (InvalidOperationException) while another one runs.</summary>
        public TestJob Start(string mode, long nowMs)
        {
            FailIfStale(nowMs);
            if (IsRunning) throw new InvalidOperationException(AlreadyRunning);
            var job = new TestJob
            {
                JobId = Guid.NewGuid().ToString("N"),
                Status = TestJob.Running,
                Mode = mode,
                StartedUnixMs = nowMs,
                LastUpdateUnixMs = nowMs,
            };
            _state.Jobs.Add(job);
            while (_state.Jobs.Count > KeptJobs) _state.Jobs.RemoveAt(0);
            _state.CurrentJobId = job.JobId;
            Save();
            return job;
        }

        /// <summary>
        /// The Test Runner began the run with <paramref name="total"/> tests. A run already under way (the Test Runner
        /// announcing it again after a domain reload) keeps its progress.
        /// </summary>
        public void RunStarted(int? total, long nowMs) => Change(nowMs, job =>
        {
            var firstStart = job.Total == null;
            job.Total = total;
            if (!firstStart) return;
            job.CurrentTestFullName = null;
            job.CurrentTestStartedUnixMs = null;
            job.LastFinishedTestFullName = null;
            job.LastFinishedUnixMs = null;
            job.Failures.Clear();
        });

        public void TestStarted(string fullName, long nowMs)
        {
            if (string.IsNullOrWhiteSpace(fullName)) return;
            Change(nowMs, job =>
            {
                job.CurrentTestFullName = fullName;
                job.CurrentTestStartedUnixMs = nowMs;
            });
        }

        /// <summary>A test (not a suite) finished; a failure is recorded with its message, up to <see cref="FailureCap"/>.</summary>
        public void LeafFinished(string fullName, bool failed, string message, long nowMs) => Change(nowMs, job =>
        {
            job.Completed++;
            job.LastFinishedTestFullName = fullName;
            job.LastFinishedUnixMs = nowMs;
            if (failed && job.Failures.Count < FailureCap)
                job.Failures.Add(new TestFailure(fullName, string.IsNullOrWhiteSpace(message) ? "Test failed" : message));
        });

        /// <summary>The run ended: `failed` when any test failed (the job then carries no result), else `succeeded`.</summary>
        public void RunFinished(TestRunOutcome outcome, long nowMs) => End(nowMs, job =>
        {
            job.Status = outcome.Summary.Failed > 0 ? TestJob.Failed : TestJob.Succeeded;
            job.Error = null;
            job.Outcome = outcome;
        });

        /// <summary>The running job ends `failed` with <paramref name="error"/> (the run could not start).</summary>
        public void FailCurrent(string error, long nowMs) => End(nowMs, job =>
        {
            job.Status = TestJob.Failed;
            job.Error = error;
        });

        /// <summary>
        /// The job with that id, or null. A running job the Test Runner never started (no total after
        /// <see cref="InitTimeoutMs"/>, while the Editor is not busy compiling or importing) is failed here.
        /// </summary>
        public TestJob Find(string jobId, long nowMs, bool editorBusy)
        {
            var job = jobId == null ? null : _state.Jobs.FirstOrDefault(candidate => candidate.JobId == jobId);
            if (job == null || !job.IsRunning || job.Total != null || editorBusy || nowMs - job.StartedUnixMs <= InitTimeoutMs) return job;
            job.Status = TestJob.Failed;
            job.Error = NeverStarted;
            job.FinishedUnixMs = nowMs;
            job.LastUpdateUnixMs = nowMs;
            if (_state.CurrentJobId == job.JobId) _state.CurrentJobId = null;
            Save();
            return job;
        }

        /// <summary>
        /// Ends the running job as `failed` with <see cref="Cleared"/> so a new run can start (a killed run leaves the job
        /// running for good: the Test Runner will never call back). Returns that job, or null when none was running.
        /// </summary>
        public TestJob ClearCurrent(long nowMs)
        {
            var job = Current;
            if (job == null) return null;
            Change(nowMs, running =>
            {
                running.Status = TestJob.Failed;
                running.Error = Cleared;
                running.FinishedUnixMs = nowMs;
                running.CurrentTestFullName = null;
                _state.CurrentJobId = null;
            });
            return job;
        }

        /// <summary>A running job that has heard nothing from the Test Runner for <see cref="StaleAfterMs"/> is abandoned.</summary>
        private void FailIfStale(long nowMs)
        {
            var job = Current;
            if (job == null || nowMs - job.LastUpdateUnixMs <= StaleAfterMs) return;
            Change(nowMs, running =>
            {
                running.Status = TestJob.Failed;
                running.Error = Stale;
                running.FinishedUnixMs = nowMs;
                running.CurrentTestFullName = null;
                _state.CurrentJobId = null;
            });
        }

        /// <summary>Forgets every job (tests).</summary>
        public void Clear()
        {
            _state.Jobs.Clear();
            _state.CurrentJobId = null;
            SessionState.EraseString(_sessionKey);
        }

        private void Change(long nowMs, Action<TestJob> change)
        {
            var job = Current;
            if (job == null) return; // a run nobody asked ucli for (the Test Runner window, another tool)
            change(job);
            job.LastUpdateUnixMs = nowMs;
            Save();
        }

        private void End(long nowMs, Action<TestJob> end) => Change(nowMs, job =>
        {
            end(job);
            job.FinishedUnixMs = nowMs;
            job.CurrentTestFullName = null;
            _state.CurrentJobId = null;
        });

        private void Save() => SessionState.SetString(_sessionKey, JsonConvert.SerializeObject(_state));

        private static TestJobStoreState Load(string sessionKey)
        {
            var json = SessionState.GetString(sessionKey, "");
            if (string.IsNullOrEmpty(json)) return new TestJobStoreState();
            try
            {
                return JsonConvert.DeserializeObject<TestJobStoreState>(json) ?? new TestJobStoreState();
            }
            catch (JsonException)
            {
                return new TestJobStoreState(); // written by an incompatible package version: start afresh
            }
        }
    }
}
