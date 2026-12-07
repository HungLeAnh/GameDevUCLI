using System.Collections.Generic;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>The add / remove / embed job list, its persistence and its recovery after a domain reload.</summary>
    public class PackageJobStoreTests
    {
        private static PackageSummary Package(string name, string version) => new PackageSummary { Name = name, Version = version, Source = "Registry" };

        [Test]
        public void AJobStartsRunningAndCompletesWithItsResult()
        {
            var store = new PackageJobStore();
            var job = store.Start("add", "com.a.b", 1000);

            store.Complete(job.JobId, null, "com.a.b", "1.0.0", 2000);

            Assert.AreEqual(PackageJob.Succeeded, job.Status);
            Assert.AreEqual("1.0.0", job.ResultVersion);
            Assert.AreEqual(2000, job.FinishedUnixMs);
            Assert.AreSame(job, store.Latest());
        }

        [Test]
        public void AFailureKeepsItsErrorText()
        {
            var store = new PackageJobStore();
            var job = store.Start("remove", "com.a.b", 1);

            store.Complete(job.JobId, "boom", null, null, 2);

            Assert.AreEqual(PackageJob.Failed, job.Status);
            Assert.AreEqual("boom", job.Error);
        }

        [Test]
        public void JobsSurviveAJsonRoundTrip()
        {
            var store = new PackageJobStore();
            var job = store.Start("embed", "com.a.b", 10);
            store.Complete(job.JobId, null, "com.a.b", "2.0.0", 20);

            var restored = PackageJobStore.FromJson(store.ToJson()).Get(job.JobId);

            Assert.AreEqual("embed", restored.Operation);
            Assert.AreEqual("com.a.b", restored.Package);
            Assert.AreEqual("2.0.0", restored.ResultVersion);
            Assert.AreEqual(20, restored.FinishedUnixMs);
        }

        [Test]
        public void BrokenJsonGivesAnEmptyStore()
        {
            Assert.IsNull(PackageJobStore.FromJson("{not json").Latest());
            Assert.IsNull(PackageJobStore.FromJson(null).Latest());
        }

        [Test]
        public void OnlyTheNewestJobsAreKept()
        {
            var store = new PackageJobStore();
            for (var i = 0; i < PackageJobStore.MaxKept + 5; i++) store.Start("add", "com.a.p" + i, i).LastUpdateUnixMs = i;

            var restored = PackageJobStore.FromJson(store.ToJson());

            Assert.IsNotNull(restored.Latest());
            Assert.AreEqual("com.a.p" + (PackageJobStore.MaxKept + 4), restored.Latest().Package);
        }

        [Test]
        public void AnAddIsSettledWhenThePackageIsInstalledAfterTheReload()
        {
            var job = new PackageJobStore().Start("add", "com.a.b@1.0.0", 100);

            PackageJobStore.Recover(job, new List<PackageSummary> { Package("com.a.b", "1.0.0") }, 200);

            Assert.AreEqual(PackageJob.Succeeded, job.Status);
            Assert.AreEqual("com.a.b", job.ResultName);
        }

        [Test]
        public void AnAddStaysRunningUntilItTimesOut()
        {
            var job = new PackageJobStore().Start("add", "com.a.b", 0);

            PackageJobStore.Recover(job, new List<PackageSummary>(), PackageJobStore.ReloadTimeoutMs - 1);
            var early = job.Status;
            PackageJobStore.Recover(job, new List<PackageSummary>(), PackageJobStore.ReloadTimeoutMs + 1);

            Assert.AreEqual(PackageJob.Running, early);
            Assert.AreEqual(PackageJob.Failed, job.Status);
            Assert.AreEqual("Package add timed out after domain reload.", job.Error);
        }

        [Test]
        public void ARemoveIsSettledWhenThePackageIsGone()
        {
            var job = new PackageJobStore().Start("remove", "com.a.b", 0);

            PackageJobStore.Recover(job, new List<PackageSummary>(), 5);

            Assert.AreEqual(PackageJob.Succeeded, job.Status);
        }

        [Test]
        public void AGitPackageIsMatchedByItsIdentifier()
        {
            var job = new PackageJobStore().Start("add", "https://host/repo.git", 0);
            var git = new PackageSummary { Name = "com.x.y", Version = "1.0.0", Source = "Git", PackageId = "com.x.y@https://host/repo.git#abc" };

            PackageJobStore.Recover(job, new List<PackageSummary> { git }, 5);

            Assert.AreEqual(PackageJob.Succeeded, job.Status);
            Assert.AreEqual("com.x.y", job.ResultName);
        }
    }
}
