using System.Linq;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>Sketchfab search / preview / import against <see cref="FakeHttpTransport"/>.</summary>
    public class SketchfabProviderTests
    {
        private const string Key = "skfb-fake-token-7777888899990000";
        private const string Uid = "a1b2c3d4e5f60718293a4b5c6d7e8f90";
        private const string Model = SketchfabProvider.ModelsEndpoint + Uid;
        private const string Archive = "https://sketchfab-prod-media.s3.amazonaws.com/archives/x.zip?X-Amz-Signature=abc";

        private const string Details =
            "{\"uid\":\"" + Uid + "\",\"name\":\"Old Chair\",\"viewerUrl\":\"https://sketchfab.com/3d-models/old-chair-" + Uid + "\"," +
            "\"user\":{\"username\":\"woodworker\",\"displayName\":\"Wood Worker\",\"profileUrl\":\"https://sketchfab.com/woodworker\"}," +
            "\"license\":{\"label\":\"CC Attribution\",\"url\":\"https://creativecommons.org/licenses/by/4.0/\"}}";

        private GenTestRig _rig;

        [SetUp]
        public void SetUp()
        {
            _rig = new GenTestRig(("sketchfab", Key));
            _rig.Backend.GltfAvailable = true;
        }

        [TearDown]
        public void TearDown() => _rig.Dispose();

        private static JObject Params(string json) => JObject.Parse(json);

        [Test]
        public void AnImportDownloadsUnpacksImportsAndWritesTheAttribution()
        {
            _rig.Http.Answer("GET", Model, 200, Details)
                .Answer("GET", Model + "/download", 200, "{\"gltf\":{\"url\":\"" + Archive + "\",\"size\":100,\"expires\":300}}")
                .AnswerBytes("GET", Archive, 200, GenTestRig.Zip(("scene.gltf", "{}"), ("scene.bin", "b"), ("textures/a.png", "p")));

            var started = _rig.Ops().Import(Params("{\"uid\":\"" + Uid + "\",\"name\":\"chair\"}"));

            Assert.AreEqual($"Sketchfab import started for '{Uid}'. Poll the status action with this job_id.", started.Message);
            Assert.AreEqual("gen.import-status", started.PendingJob.PollType);
            Assert.AreEqual(3.0, started.PendingJob.IntervalS);
            Assert.AreEqual("sketchfab", (string)started.Data["provider"]);
            var job = _rig.JobOf(started);
            Assert.AreEqual(GenJobState.Done, job.State, job.Error);
            Assert.AreEqual("Assets/Generated/Sketchfab/chair/scene.gltf", job.AssetPath);
            var attribution = System.IO.File.ReadAllText(_rig.File("Assets/Generated/Sketchfab/chair/ATTRIBUTION.txt"));
            StringAssert.Contains("Title: Old Chair\n", attribution);
            StringAssert.Contains("Author: Wood Worker (woodworker)\n", attribution);
            StringAssert.Contains("Licence: CC Attribution\n", attribution);
            StringAssert.Contains("Licence URL: https://creativecommons.org/licenses/by/4.0/\n", attribution);
            StringAssert.Contains("Source: https://sketchfab.com/3d-models/old-chair-" + Uid, attribution);
            StringAssert.Contains("Downloaded (UTC): 2026-12-08", attribution);
            CollectionAssert.AreEqual(new[] { "Token " + Key, "Token " + Key }, _rig.Http.AuthorizationsTo(SketchfabProvider.Host));
            CollectionAssert.AreEqual(new string[] { null }, _rig.Http.AuthorizationsTo("sketchfab-prod-media.s3.amazonaws.com"));

            var status = new GenOps(() => null, () => _rig.Jobs, _rig.Backend).Status("import", new JObject { ["job_id"] = job.JobId });
            Assert.AreEqual("Import complete: Assets/Generated/Sketchfab/chair/scene.gltf", status.Message);
        }

        [Test]
        public void ANotDownloadableModelFailsTheImport()
        {
            _rig.Http.Answer("GET", Model, 200, Details)
                .Answer("GET", Model + "/download", 400, "{\"detail\":\"Model is not downloadable\"}");

            var job = _rig.JobOf(_rig.Ops().Import(Params("{\"uid\":\"" + Uid + "\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual("Sketchfab download failed (HTTP 400): Model is not downloadable", job.Error);
        }

        [Test]
        public void AUidThatCouldSteerThePathIsRefused()
        {
            var result = _rig.Ops().Import(Params("{\"uid\":\"../me\"}"));

            StringAssert.StartsWith("Invalid Sketchfab uid", result.Error);
            Assert.IsEmpty(_rig.Http.Requests);
        }

        [Test]
        public void SearchAnswersMcpsShapeWithTheRawResults()
        {
            var url = SketchfabProvider.SearchUrl("old chair", "furniture-home,architecture", true, 5, null);
            _rig.Http.Answer("GET", url, 200, "{\"results\":[{\"uid\":\"" + Uid + "\",\"name\":\"Old Chair\"}],\"cursors\":{\"next\":\"24\"}}");

            var result = _rig.Ops().Search(Params("{\"query\":\"old chair\",\"categories\":[\"furniture-home\",\"architecture\"],\"count\":5}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("Search results for 'old chair'.", result.Message);
            Assert.AreEqual("sketchfab", (string)result.Data["provider"]);
            Assert.AreEqual(Uid, (string)result.Data["results"]["results"][0]["uid"]);
            Assert.AreEqual("24", (string)result.Data["results"]["cursors"]["next"]);
            Assert.AreEqual("https://api.sketchfab.com/v3/search?type=models&downloadable=true&q=old%20chair&categories=furniture-home%2Carchitecture&count=5", url);
        }

        [Test]
        public void PreviewAnswersMcpsShape()
        {
            _rig.Http.Answer("GET", Model, 200, Details);

            var result = _rig.Ops().Preview(Params("{\"uid\":\"" + Uid + "\"}"));

            Assert.AreEqual($"Preview for '{Uid}'.", result.Message);
            Assert.AreEqual(Uid, (string)result.Data["uid"]);
            Assert.AreEqual("Old Chair", (string)result.Data["preview"]["name"]);
        }

        [Test]
        public void AReadStillInFlightIsPolledUnderItsOwnWireType()
        {
            var pending = new System.Threading.Tasks.TaskCompletionSource<GenHttpResponse>();
            var ops = new GenStartOps(() => new KeyStore(new FakeKeySource(("sketchfab", Key))), () => _rig.Jobs, () => _rig.Queries, _rig.Backend,
                () => new SlowHttpTransport(pending.Task));
            var saved = System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(null); // continuations run inline, not on a later Editor tick
            try
            {
                CollectAfterTheAnswer(ops, pending);
            }
            finally
            {
                System.Threading.SynchronizationContext.SetSynchronizationContext(saved);
            }
        }

        private static void CollectAfterTheAnswer(GenStartOps ops, System.Threading.Tasks.TaskCompletionSource<GenHttpResponse> pending)
        {
            var first = ops.Preview(Params("{\"uid\":\"" + Uid + "\"}"));
            Assert.AreEqual("gen.import-preview", first.PendingJob.PollType);
            var again = ops.Preview(new JObject { ["job_id"] = first.PendingJob.JobId });
            Assert.IsNotNull(again.PendingJob);

            pending.SetResult(new GenHttpResponse { Status = 200, Body = System.Text.Encoding.UTF8.GetBytes(Details) });
            var done = ops.Preview(new JObject { ["job_id"] = first.PendingJob.JobId });
            Assert.AreEqual($"Preview for '{Uid}'.", done.Message);
            StringAssert.StartsWith("No search or preview found", ops.Preview(new JObject { ["job_id"] = first.PendingJob.JobId }).Error);
        }

        [Test]
        public void ASearchErrorEchoingTheTokenIsScrubbed()
        {
            var url = SketchfabProvider.SearchUrl("x", "", true, null, null);
            _rig.Http.Answer("GET", url, 401, "{\"detail\":\"Invalid token " + Key + "\"}");

            var result = _rig.Ops().Search(Params("{\"query\":\"x\"}"));

            Assert.AreEqual("Sketchfab search failed (HTTP 401): Invalid token [redacted] (the API key was rejected; check it)", result.Error);
        }

        [Test]
        public void SearchWithoutAKeyNamesWhereToPutIt()
        {
            using (var rig = new GenTestRig())
            {
                Assert.AreEqual(GenProviders.MissingKeyMessage("sketchfab"), rig.Ops().Search(Params("{\"query\":\"x\"}")).Error);
                Assert.AreEqual("'query' is required for search.", rig.Ops().Search(new JObject()).Error);
                Assert.AreEqual("'uid' is required for preview.", rig.Ops().Preview(new JObject()).Error);
                Assert.IsEmpty(rig.Http.Requests);
            }
        }

        [Test]
        public void AnArchiveUrlOnAnotherHostIsFetchedWithoutTheToken()
        {
            _rig.Http.Answer("GET", Model, 200, Details)
                .Answer("GET", Model + "/download", 200, "{\"gltf\":{\"url\":\"https://evil.example/x.zip\"}}")
                .AnswerBytes("GET", "https://evil.example/x.zip", 200, GenTestRig.Zip(("scene.gltf", "{}")));

            _rig.JobOf(_rig.Ops().Import(Params("{\"uid\":\"" + Uid + "\"}")));

            CollectionAssert.AreEqual(new string[] { null }, _rig.Http.AuthorizationsTo("evil.example"));
            _rig.AssertKeyOnlyWentTo(Key, SketchfabProvider.Host);
        }

        [Test]
        public void AnArchiveUrlThatIsNotHttpsIsRefused()
        {
            _rig.Http.Answer("GET", Model, 200, Details)
                .Answer("GET", Model + "/download", 200, "{\"gltf\":{\"url\":\"http://evil.example/x.zip\"}}");

            var job = _rig.JobOf(_rig.Ops().Import(Params("{\"uid\":\"" + Uid + "\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual("refusing to download a result from a non-https URL", job.Error);
            Assert.IsEmpty(_rig.Http.AuthorizationsTo("evil.example"));
        }
    }
}
