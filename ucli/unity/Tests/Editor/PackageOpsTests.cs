using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>`pkg *` against a fake Package Manager: no test touches a project's manifest or installs a package.</summary>
    public class PackageOpsTests
    {
        private FakePackageBackend backend;
        private long now;

        [SetUp]
        public void UseTheFake()
        {
            backend = new FakePackageBackend();
            now = 1000;
            PackageOps.Use(backend, () => now);
        }

        [TearDown]
        public void PutTheRealBackendBack()
        {
            PackageOps.UseUnity();
            backend.Dispose();
        }

        private static JObject P(string json) => JObject.Parse(json);

        private static PackageSummary Package(string name, params string[] dependsOn)
        {
            var package = new PackageSummary { Name = name, Version = "1.0.0", DisplayName = name, Source = "Registry" };
            foreach (var dependency in dependsOn) package.Dependencies.Add(new KeyValuePair<string, string>(dependency, "1.0.0"));
            return package;
        }

        [Test]
        public void AddStartsAJobAndAnswersPendingOnPkgStatus()
        {
            var result = PackageOps.Add(P("{\"package\":\"Com.Unity.Cinemachine\"}"));

            Assert.IsTrue(result.IsPending);
            Assert.AreEqual(PackageOps.StatusType, result.PendingJob.PollType);
            CollectionAssert.Contains(backend.Calls, "add com.unity.cinemachine");
            Assert.AreEqual("add", (string)result.Data["operation"]);
            Assert.AreEqual("com.unity.cinemachine", (string)result.Data["package_"]);
        }

        [Test]
        public void AddWarnsAboutAGitSource()
        {
            var result = PackageOps.Add(P("{\"package\":\"https://host/repo.git\"}"));

            StringAssert.StartsWith("WARNING:", result.Message);
            StringAssert.Contains("git URL", (string)result.Data["warning"]);
        }

        [Test]
        public void AddRefusesAnInvalidIdentifierWithoutCallingTheManager()
        {
            var result = PackageOps.Add(P("{\"package\":\"nope\"}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.IsEmpty(backend.Calls);
        }

        [Test]
        public void StatusStaysPendingWhileTheRequestRunsAndThenReportsTheOutcome()
        {
            var started = PackageOps.Add(P("{\"package\":\"com.a.b\"}"));
            var id = started.PendingJob.JobId;

            var running = PackageOps.Status(P($"{{\"job_id\":\"{id}\"}}"));
            backend.Next.ResultName = "com.a.b";
            backend.Next.ResultVersion = "1.2.3";
            backend.Next.IsCompleted = true;
            now = 2000;
            var done = PackageOps.Status(P($"{{\"job_id\":\"{id}\"}}"));

            Assert.IsTrue(running.IsPending);
            Assert.IsFalse(done.IsPending);
            Assert.AreEqual("succeeded", (string)done.Data["status"]);
            Assert.AreEqual("1.2.3", (string)done.Data["result_version"]);
            Assert.AreEqual(2000, (long)done.Data["finished_unix_ms"]);
        }

        [Test]
        public void AFailedRequestIsReportedAsAFailedJobWithItsMessage()
        {
            var id = PackageOps.Add(P("{\"package\":\"com.a.b\"}")).PendingJob.JobId;
            backend.Next.Error = "no such package";
            backend.Next.IsCompleted = true;

            var result = PackageOps.Status(P($"{{\"job_id\":\"{id}\"}}"));

            Assert.AreEqual("failed", (string)result.Data["status"]);
            StringAssert.Contains("no such package", result.Message);
        }

        [Test]
        public void StatusOfAnUnknownJobIsAnError()
        {
            Assert.AreEqual("No job found with ID 'x'.", PackageOps.Status(P("{\"job_id\":\"x\"}")).Error);
        }

        [Test]
        public void StatusWithNoIdAndNoJobsSaysSo()
        {
            var result = PackageOps.Status(P("{}"));

            Assert.IsTrue(result.IsSuccess);
            Assert.AreEqual("No package jobs found.", result.Message);
        }

        [Test]
        public void RemoveIsRefusedWhileAnotherPackageDependsOnItUnlessForced()
        {
            backend.Installed.Add(Package("com.a.b"));
            backend.Installed.Add(Package("com.c.d", "com.a.b"));

            var refused = PackageOps.Remove(P("{\"package\":\"com.a.b\"}"));
            var forced = PackageOps.Remove(P("{\"package\":\"com.a.b\",\"force\":true}"));

            StringAssert.Contains("1 installed package(s) depend on it: com.c.d", refused.Error);
            Assert.IsTrue(forced.IsPending);
            CollectionAssert.Contains(backend.Calls, "remove com.a.b");
        }

        [Test]
        public void ListIsFinalAtOnceWhenTheManagerIsQuickAndPendingOtherwise()
        {
            backend.Next = new FakePackageRequest { IsCompleted = false };
            var waiting = PackageOps.List(P("{}"));
            backend.Next.Items = new List<PackageSummary> { Package("com.a.b") };
            backend.Next.IsCompleted = true;
            var done = PackageOps.Status(P($"{{\"job_id\":\"{waiting.PendingJob.JobId}\"}}"));

            Assert.IsTrue(waiting.IsPending);
            Assert.AreEqual(1, (int)done.Data["count"]);
            CollectionAssert.AreEqual(new[] { "name", "version", "display_name", "source" }, ((JObject)done.Data["packages"][0]).Properties().Select(p => p.Name));
        }

        [Test]
        public void SearchTruncatesLongDescriptions()
        {
            var found = Package("com.a.b");
            found.Description = new string('x', PackageOps.DescriptionLimit + 50);
            backend.Next = new FakePackageRequest { IsCompleted = true, Items = new List<PackageSummary> { found } };

            var result = PackageOps.Search(P("{\"query\":\"b\"}"));

            Assert.IsFalse(result.IsPending);
            Assert.IsTrue(((string)result.Data["packages"][0]["description"]).EndsWith("..."));
            Assert.AreEqual(PackageOps.DescriptionLimit + 3, ((string)result.Data["packages"][0]["description"]).Length);
        }

        [Test]
        public void ASearchOrListFailureIsAnError()
        {
            backend.Next = new FakePackageRequest { IsCompleted = true, Error = "offline" };

            Assert.AreEqual("Package search failed: offline", PackageOps.Search(P("{\"query\":\"b\"}")).Error);
            Assert.AreEqual("Failed to list packages: offline", PackageOps.List(P("{}")).Error);
        }

        [Test]
        public void InfoDescribesAnInstalledPackageAndRefusesAnUnknownOne()
        {
            backend.Installed.Add(Package("com.a.b", "com.x.y"));

            var info = PackageOps.Info(P("{\"package\":\"COM.A.B\"}"));
            var missing = PackageOps.Info(P("{\"package\":\"com.q.r\"}"));

            Assert.AreEqual(1, (int)info.Data["dependency_count"]);
            Assert.AreEqual("com.x.y", (string)info.Data["dependencies"][0]["name"]);
            Assert.AreEqual("Package 'com.q.r' is not installed.", missing.Error);
        }

        [Test]
        public void RegistriesAreReadAndWrittenThroughTheManifestAndResolveIsTriggered()
        {
            File.WriteAllText(backend.ManifestPath, "{\"dependencies\":{}}");

            var added = PackageOps.AddRegistry(P("{\"name\":\"R\",\"url\":\"https://r\",\"scopes\":[\"com.r\"]}"));
            var listed = PackageOps.Registries(P("{}"));
            var removed = PackageOps.RemoveRegistry(P("{\"name\":\"R\"}"));

            Assert.IsTrue(added.IsSuccess, added.Error);
            Assert.AreEqual(1, (int)listed.Data["count"]);
            Assert.AreEqual("Removed scoped registry 'R'.", removed.Message);
            Assert.AreEqual(2, backend.Resolves);
        }

        [Test]
        public void AddRegistryNeedsScopesAndAManifest()
        {
            Assert.AreEqual("'scopes' parameter is required (array of scope strings).", PackageOps.AddRegistry(P("{\"name\":\"R\",\"url\":\"u\"}")).Error);
            Assert.AreEqual("Packages/manifest.json not found.", PackageOps.AddRegistry(P("{\"name\":\"R\",\"url\":\"u\",\"scopes\":\"a\"}")).Error);
        }

        [Test]
        public void ResolveAsksTheManager()
        {
            var result = PackageOps.Resolve(P("{}"));

            Assert.IsTrue(result.IsSuccess);
            Assert.AreEqual(1, backend.Resolves);
        }

        [Test]
        public void EmbedStartsAJob()
        {
            var result = PackageOps.Embed(P("{\"package\":\"com.a.b\"}"));

            Assert.IsTrue(result.IsPending);
            CollectionAssert.Contains(backend.Calls, "embed com.a.b");
        }
    }
}
