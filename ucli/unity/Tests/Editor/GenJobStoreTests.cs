using System.Collections.Generic;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>The `gen` job list: start, cancel, settle, persistence across a domain reload.</summary>
    public class GenJobStoreTests
    {
        [Test]
        public void AJobStartsQueuedWithA32HexId()
        {
            var job = new GenJobStore().Start("image", "fal");

            Assert.AreEqual(GenJobState.Queued, job.State);
            StringAssert.IsMatch("^[0-9a-f]{32}$", job.JobId);
            Assert.AreEqual("queued", job.StateName);
        }

        [Test]
        public void CancelingAQueuedJobCancelsItAtOnce()
        {
            var store = new GenJobStore();
            var job = store.Start("audio", "fal");

            Assert.IsTrue(store.RequestCancel(job.JobId));
            Assert.AreEqual(GenJobState.Canceled, job.State);
        }

        [Test]
        public void CancelingARunningJobFiresItsTokenAndLeavesTheEndToItsRunner()
        {
            var store = new GenJobStore();
            var job = store.Start("model", "tripo");
            var token = store.TokenFor(job.JobId);
            store.Update(job, GenJobState.Running, 0.3f);

            Assert.IsTrue(store.RequestCancel(job.JobId));
            Assert.IsTrue(token.IsCancellationRequested);
            Assert.IsTrue(job.CancelRequested);
            Assert.AreEqual(GenJobState.Running, job.State);

            store.Settle(job, GenJobState.Canceled, null);
            Assert.AreEqual(GenJobState.Canceled, job.State);
        }

        [Test]
        public void AFinalOrUnknownJobCannotBeCanceled()
        {
            var store = new GenJobStore();
            var job = store.Start("image", "fal");
            store.Settle(job, GenJobState.Done, null, "Assets/Generated/Images/a.png", "g1");

            Assert.IsFalse(store.RequestCancel(job.JobId));
            Assert.IsFalse(store.RequestCancel("nope"));
            Assert.IsFalse(store.RequestCancel(null));
        }

        [Test]
        public void ADoneJobHoldsItsAssetAndFullProgress()
        {
            var store = new GenJobStore();
            var job = store.Start("image", "fal");

            store.Settle(job, GenJobState.Done, null, "Assets/Generated/Images/a.png", "g1");

            Assert.AreEqual(1f, job.Progress);
            Assert.AreEqual("Assets/Generated/Images/a.png", job.AssetPath);
            Assert.AreEqual("g1", job.AssetGuid);
            Assert.IsNull(job.Error);
        }

        [Test]
        public void AFinalJobDoesNotMoveAgain()
        {
            var store = new GenJobStore();
            var job = store.Start("image", "fal");
            store.Settle(job, GenJobState.Failed, "boom");

            store.Update(job, GenJobState.Running, 0.5f);
            store.Settle(job, GenJobState.Done, null, "x", "y");

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual("boom", job.Error);
        }

        [Test]
        public void ProgressIsClampedToZeroOne()
        {
            var store = new GenJobStore();
            var job = store.Start("image", "fal");

            store.Update(job, GenJobState.Running, 7f);

            Assert.AreEqual(1f, job.Progress);
        }

        [Test]
        public void EveryChangeIsSaved()
        {
            var saved = new List<string>();
            var store = new GenJobStore(saved.Add);
            var job = store.Start("image", "fal");
            store.Update(job, GenJobState.Running, 0.5f);
            store.Settle(job, GenJobState.Done, null, "Assets/a.png", "g");

            Assert.AreEqual(3, saved.Count);
            StringAssert.Contains("\"state\":\"done\"", saved[2]);
        }

        [Test]
        public void AfterAReloadFinalJobsAreKeptAndUnfinishedOnesComeBackFailed()
        {
            var store = new GenJobStore();
            var done = store.Start("image", "fal");
            store.Settle(done, GenJobState.Done, null, "Assets/a.png", "g");
            var running = store.Start("model", "meshy");
            store.Update(running, GenJobState.Running, 0.4f);

            var restored = GenJobStore.FromJson(store.ToJson());

            Assert.AreEqual(GenJobState.Done, restored.Get(done.JobId).State);
            Assert.AreEqual("Assets/a.png", restored.Get(done.JobId).AssetPath);
            Assert.AreEqual(GenJobState.Failed, restored.Get(running.JobId).State);
            Assert.AreEqual(GenJobStore.InterruptedError, restored.Get(running.JobId).Error);
            Assert.AreEqual("meshy", restored.Get(running.JobId).Provider);
        }

        [Test]
        public void BrokenSavedJsonGivesAnEmptyStore()
        {
            Assert.IsNull(GenJobStore.FromJson("{not json").Get("x"));
            Assert.IsNull(GenJobStore.FromJson(null).Get("x"));
        }

        [Test]
        public void OldFinalJobsArePrunedButRunningOnesStay()
        {
            var store = new GenJobStore();
            var running = store.Start("model", "tripo");
            store.Update(running, GenJobState.Running, 0f);
            var first = store.Start("image", "fal");
            store.Settle(first, GenJobState.Done, null, "a", "b");
            for (var i = 0; i < GenJobStore.MaxKept; i++) store.Settle(store.Start("image", "fal"), GenJobState.Failed, "x");

            Assert.IsNotNull(store.Get(running.JobId));
            Assert.IsNull(store.Get(first.JobId));
        }

        [Test]
        public void TheSavedJsonHoldsNoKeyField()
        {
            var store = new GenJobStore();
            store.Start("image", "fal");

            var json = store.ToJson();

            StringAssert.DoesNotContain("key", json.ToLowerInvariant());
            StringAssert.DoesNotContain("token", json.ToLowerInvariant());
        }
    }
}
