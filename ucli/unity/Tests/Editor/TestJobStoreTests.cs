using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// The test jobs `test.run` starts and `test.job` reports: their progress from the Test Runner's callbacks, their end
    /// state, the JSON the client renders (the shape of tests/fixtures/test_job_*.json and the test/run golden), and their
    /// survival across a domain reload (the store lives in SessionState; a new store on the same key is what the next
    /// domain sees).
    /// </summary>
    public class TestJobStoreTests
    {
        private string _key;
        private TestJobStore _store;

        [SetUp]
        public void NewStore()
        {
            _key = "Ucli.Tests.TestJobs." + Guid.NewGuid().ToString("N");
            _store = new TestJobStore(_key);
        }

        [TearDown]
        public void ForgetStore() => _store.Clear();

        private static TestJobView View(long now, bool includeFailedTests = true, bool focused = false, bool compiling = false,
            bool updating = false) =>
            new TestJobView(now, focused, compiling, updating, includeFailedTests);

        private static TestRunOutcome Outcome(int passed, int failed, int skipped, params TestLeafResult[] leaves) =>
            new TestRunOutcome(new TestRunSummary(passed + failed + skipped, passed, failed, skipped, 0.25, failed > 0 ? "Failed" : "Passed"),
                leaves.ToList());

        private static TestLeafResult Leaf(string fullName, string state, string message = "") =>
            new TestLeafResult(fullName.Split('.').Last(), fullName, state, 0.01, message, "at x", "");

        [Test]
        public void AStartedJobIsRunningWithTheShapeTheClientReads()
        {
            var job = _store.Start("EditMode", 1000);

            var json = job.ToJson(View(1000));

            Assert.AreEqual(32, job.JobId.Length);
            Assert.AreEqual(
                "{\"job_id\":\"" + job.JobId + "\",\"status\":\"running\",\"mode\":\"EditMode\",\"started_unix_ms\":1000," +
                "\"finished_unix_ms\":null,\"last_update_unix_ms\":1000,\"progress\":{\"completed\":0,\"total\":null," +
                "\"current_test_full_name\":null,\"current_test_started_unix_ms\":null,\"last_finished_test_full_name\":null," +
                "\"last_finished_unix_ms\":null,\"stuck_suspected\":false,\"editor_is_focused\":false,\"blocked_reason\":null," +
                "\"failures_so_far\":[],\"failures_capped\":false},\"error\":null,\"result\":null}",
                json.ToString(Formatting.None));
            Assert.IsTrue(_store.IsRunning);
        }

        [Test]
        public void ProgressCountsFinishedLeavesAndRecordsTheFailures()
        {
            var job = _store.Start("EditMode", 0);
            _store.RunStarted(3, 10);
            _store.TestStarted("A.First", 20);
            _store.LeafFinished("A.First", false, null, 30);
            _store.TestStarted("A.Second", 40);
            _store.LeafFinished("A.Second", true, "  Expected: 1\n  But was:  2\n", 50);

            var progress = _store.Find(job.JobId, 60, false).ToJson(View(60))["progress"];

            Assert.AreEqual(2, (int)progress["completed"]);
            Assert.AreEqual(3, (int)progress["total"]);
            Assert.AreEqual("A.Second", (string)progress["current_test_full_name"]);
            Assert.AreEqual(40, (long)progress["current_test_started_unix_ms"]);
            Assert.AreEqual("A.Second", (string)progress["last_finished_test_full_name"]);
            Assert.AreEqual(50, (long)progress["last_finished_unix_ms"]);
            Assert.AreEqual("[{\"full_name\":\"A.Second\",\"message\":\"  Expected: 1\\n  But was:  2\\n\"}]",
                progress["failures_so_far"].ToString(Formatting.None));
        }

        [Test]
        public void AFailureWithoutAMessageIsRecordedAsTestFailed()
        {
            var job = _store.Start("EditMode", 0);
            _store.LeafFinished("A.Broken", true, " ", 1);

            Assert.AreEqual("Test failed", (string)_store.Find(job.JobId, 1, false).ToJson(View(1))["progress"]["failures_so_far"][0]["message"]);
        }

        [Test]
        public void FailuresStopBeingRecordedAtTheCapAndTheCapIsReported()
        {
            var job = _store.Start("EditMode", 0);
            for (var i = 0; i < TestJobStore.FailureCap + 3; i++) _store.LeafFinished("A.T" + i, true, "no", i);

            var progress = _store.Find(job.JobId, 100, false).ToJson(View(100))["progress"];

            Assert.AreEqual(TestJobStore.FailureCap, progress["failures_so_far"].Count());
            Assert.IsTrue((bool)progress["failures_capped"]);
            Assert.AreEqual(TestJobStore.FailureCap + 3, (int)progress["completed"]);
        }

        [Test]
        public void ASuccessfulRunCarriesItsSummaryAndItsNonPassingResults()
        {
            var job = _store.Start("EditMode", 0);
            _store.RunStarted(2, 1);
            _store.TestStarted("A.Pass", 2);
            _store.RunFinished(Outcome(1, 0, 1, Leaf("A.Pass", "Passed"), Leaf("A.Skip", "Skipped:Ignored", "later")), 9);

            var json = _store.Find(job.JobId, 10, false).ToJson(View(10));

            Assert.AreEqual("succeeded", (string)json["status"]);
            Assert.AreEqual(9, (long)json["finished_unix_ms"]);
            Assert.AreEqual(JTokenType.Null, json["progress"]["current_test_full_name"].Type);
            Assert.AreEqual(2, (long)json["progress"]["current_test_started_unix_ms"]);
            Assert.AreEqual(
                "{\"mode\":\"EditMode\",\"summary\":{\"total\":2,\"passed\":1,\"failed\":0,\"skipped\":1,\"durationSeconds\":0.25," +
                "\"resultState\":\"Passed\"},\"results\":[{\"name\":\"Skip\",\"fullName\":\"A.Skip\",\"state\":\"Skipped:Ignored\"," +
                "\"durationSeconds\":0.01,\"message\":\"later\",\"stackTrace\":\"at x\",\"output\":\"\"}]}",
                json["result"].ToString(Formatting.None));
            Assert.IsFalse(_store.IsRunning);
        }

        [Test]
        public void WithoutFailedTestDetailsTheResultListIsNull()
        {
            var job = _store.Start("EditMode", 0);
            _store.RunFinished(Outcome(1, 0, 0, Leaf("A.Pass", "Passed")), 5);

            Assert.AreEqual(JTokenType.Null, _store.Find(job.JobId, 5, false).ToJson(View(5, includeFailedTests: false))["result"]["results"].Type);
        }

        [Test]
        public void ARunWithFailingTestsEndsFailedWithoutAnErrorOrAResult()
        {
            var job = _store.Start("EditMode", 0);
            _store.LeafFinished("A.Bad", true, "boom", 1);
            _store.RunFinished(Outcome(0, 1, 0, Leaf("A.Bad", "Failed", "boom")), 2);

            var json = _store.Find(job.JobId, 3, false).ToJson(View(3));

            Assert.AreEqual("failed", (string)json["status"]);
            Assert.AreEqual(JTokenType.Null, json["error"].Type);
            Assert.AreEqual(JTokenType.Null, json["result"].Type);
            Assert.AreEqual("A.Bad", (string)json["progress"]["failures_so_far"][0]["full_name"]);
        }

        [Test]
        public void ARunningJobSurvivesADomainReloadAndIsFinishedByTheNextDomain()
        {
            var job = _store.Start("PlayMode", 0);
            _store.RunStarted(4, 1);
            _store.TestStarted("A.One", 2);
            _store.LeafFinished("A.One", true, "first", 3);

            var afterReload = new TestJobStore(_key);
            var restored = afterReload.Find(job.JobId, 4, false);

            Assert.IsTrue(afterReload.IsRunning);
            Assert.AreEqual(job.JobId, afterReload.CurrentJobId);
            Assert.AreEqual("PlayMode", restored.Mode);
            Assert.AreEqual(1, (int)restored.ToJson(View(4))["progress"]["completed"]);
            Assert.AreEqual(4, (int)restored.ToJson(View(4))["progress"]["total"]);
            Assert.AreEqual("first", (string)restored.ToJson(View(4))["progress"]["failures_so_far"][0]["message"]);

            afterReload.LeafFinished("A.Two", false, null, 5);
            afterReload.RunFinished(Outcome(3, 1, 0), 6);

            var final = new TestJobStore(_key).Find(job.JobId, 7, false).ToJson(View(7));
            Assert.AreEqual("failed", (string)final["status"]);
            Assert.AreEqual(2, (int)final["progress"]["completed"]);
            Assert.AreEqual(6, (long)final["finished_unix_ms"]);
        }

        [Test]
        public void ASecondRunWhileOneIsRunningIsRefused()
        {
            _store.Start("EditMode", 0);

            Assert.Throws<InvalidOperationException>(() => _store.Start("EditMode", 1));
        }

        [Test]
        public void AJobTheTestRunnerNeverStartsFailsAfterTheInitTimeoutUnlessTheEditorIsBusy()
        {
            var job = _store.Start("EditMode", 0);

            Assert.AreEqual("running", _store.Find(job.JobId, TestJobStore.InitTimeoutMs + 1, true).Status);
            Assert.AreEqual("running", _store.Find(job.JobId, TestJobStore.InitTimeoutMs - 1, false).Status);

            var timedOut = _store.Find(job.JobId, TestJobStore.InitTimeoutMs + 1, false);

            Assert.AreEqual("failed", timedOut.Status);
            Assert.AreEqual("Test job failed to initialize (tests did not start within timeout)", timedOut.Error);
            Assert.IsFalse(_store.IsRunning);
        }

        [Test]
        public void ClearingTheRunningJobFailsItAndLetsANewRunStart()
        {
            var job = _store.Start("EditMode", 0);
            _store.RunStarted(10, 1);

            var cleared = _store.ClearCurrent(5);

            Assert.AreEqual(job.JobId, cleared.JobId);
            Assert.IsFalse(_store.IsRunning);
            var after = _store.Find(job.JobId, 6, false);
            Assert.AreEqual("failed", after.Status);
            Assert.AreEqual(TestJobStore.Cleared, after.Error);
            Assert.DoesNotThrow(() => _store.Start("EditMode", 7));
        }

        [Test]
        public void ClearingWhenNothingRunsReturnsNull()
        {
            Assert.IsNull(_store.ClearCurrent(1));
        }

        [Test]
        public void AJobThatHeardNothingForTenMinutesIsAbandonedWhenANewRunStarts()
        {
            var old = _store.Start("EditMode", 0);
            _store.RunStarted(10, 1);

            Assert.Throws<InvalidOperationException>(() => _store.Start("EditMode", TestJobStore.StaleAfterMs));
            var next = _store.Start("EditMode", TestJobStore.StaleAfterMs + 2);

            Assert.AreNotEqual(old.JobId, next.JobId);
            Assert.AreEqual(TestJobStore.Stale, _store.Find(old.JobId, TestJobStore.StaleAfterMs + 3, false).Error);
        }

        [Test]
        public void AFailedStartEndsTheJobWithTheError()
        {
            var job = _store.Start("EditMode", 0);

            _store.FailCurrent("no test assemblies", 3);

            var json = _store.Find(job.JobId, 4, false).ToJson(View(4));
            Assert.AreEqual("failed", (string)json["status"]);
            Assert.AreEqual("no test assemblies", (string)json["error"]);
            Assert.IsFalse(_store.IsRunning);
        }

        [Test]
        public void ATestRunningPastTheThresholdIsSuspectedStuckWithTheLikelyReason()
        {
            var job = _store.Start("EditMode", 0);
            _store.RunStarted(1, 0);
            _store.TestStarted("A.Slow", 0);
            var late = TestJobStore.StuckAfterMs + 1;

            Assert.IsFalse((bool)job.ToJson(View(TestJobStore.StuckAfterMs - 1))["progress"]["stuck_suspected"]);
            Assert.AreEqual("editor_unfocused", (string)job.ToJson(View(late))["progress"]["blocked_reason"]);
            Assert.AreEqual("compiling", (string)job.ToJson(View(late, focused: true, compiling: true))["progress"]["blocked_reason"]);
            Assert.AreEqual("asset_import", (string)job.ToJson(View(late, focused: true, updating: true))["progress"]["blocked_reason"]);
            Assert.AreEqual("unknown", (string)job.ToJson(View(late, focused: true))["progress"]["blocked_reason"]);
            Assert.IsTrue((bool)job.ToJson(View(late, focused: true))["progress"]["stuck_suspected"]);
            Assert.IsTrue((bool)job.ToJson(View(late, focused: true))["progress"]["editor_is_focused"]);
        }

        [Test]
        public void AnUnknownJobIsNotFound()
        {
            Assert.IsNull(_store.Find("nope", 0, false));
            Assert.IsNull(_store.Find(null, 0, false));
        }

        [Test]
        public void OnlyTheLatestJobsAreKept()
        {
            var ids = new List<string>();
            for (var i = 0; i <= TestJobStore.KeptJobs; i++)
            {
                ids.Add(_store.Start("EditMode", i).JobId);
                _store.RunFinished(Outcome(1, 0, 0), i);
            }

            Assert.IsNull(_store.Find(ids[0], 100, false));
            Assert.IsNotNull(_store.Find(ids.Last(), 100, false));
        }

        [Test]
        public void CallbacksOfARunNoJobStartedChangeNothing()
        {
            _store.RunStarted(3, 0);
            _store.TestStarted("A.X", 0);
            _store.LeafFinished("A.X", true, "x", 0);
            _store.RunFinished(Outcome(0, 1, 0), 0);

            Assert.IsFalse(_store.IsRunning);
            Assert.IsNull(_store.CurrentJobId);
        }
    }
}
