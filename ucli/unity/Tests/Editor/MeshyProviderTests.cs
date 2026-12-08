using System.Linq;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>Meshy (one-call v2) against <see cref="FakeHttpTransport"/>.</summary>
    public class MeshyProviderTests
    {
        private const string Key = "msy-fake-key-9999000011112222";
        private const string Task = "https://api.meshy.ai/openapi/v2/tasks/0193abc";
        private const string File = "https://assets.meshy.ai/0193abc/model.fbx?Expires=1";

        private GenTestRig _rig;

        [SetUp]
        public void SetUp() => _rig = new GenTestRig(("meshy", Key));

        [TearDown]
        public void TearDown() => _rig.Dispose();

        private static JObject Params(string json) => JObject.Parse(json);

        private void ScriptTask(string submitUrl)
        {
            _rig.Http.Answer("POST", submitUrl, 202, "{\"id\":\"0193abc\",\"status\":\"PENDING\",\"progress\":0,\"output\":null,\"result\":\"0193abc\"}")
                .Answer("GET", Task, 200, "{\"id\":\"0193abc\",\"status\":\"IN_PROGRESS\",\"progress\":40}")
                .Answer("GET", Task, 200, "{\"id\":\"0193abc\",\"status\":\"SUCCEEDED\",\"progress\":100,\"output\":{\"model_urls\":{\"fbx\":\"" + File + "\",\"glb\":\"https://assets.meshy.ai/x.glb\"}}}")
                .AnswerBytes("GET", File, 200, new byte[] { 1, 2, 3, 4 });
        }

        [Test]
        public void TextToModelIsOneTexturedTaskThenAnImportedFbx()
        {
            ScriptTask(MeshyProvider.TextEndpoint);

            var started = _rig.Ops().Generate("model", Params("{\"prompt\":\"wooden crate\",\"provider\":\"meshy\",\"format\":\"fbx\",\"targetSize\":2}"));

            Assert.AreEqual("3D generation started with 'meshy'. Poll the status action with this job_id.", started.Message);
            Assert.AreEqual("gen.model-status", started.PendingJob.PollType);
            var job = _rig.JobOf(started);
            Assert.AreEqual(GenJobState.Done, job.State, job.Error);
            Assert.AreEqual("Assets/Generated/Models/wooden_crate.fbx", job.AssetPath);
            Assert.AreEqual((job.AssetPath, (string)null, 2f), _rig.Backend.Settings.Single());
            var body = _rig.BodySentTo("POST", MeshyProvider.TextEndpoint);
            Assert.IsNull(body["mode"], "the deprecated preview/refine mode is not sent");
            Assert.AreEqual("wooden crate", (string)body["prompt"]);
            Assert.AreEqual(MeshyProvider.DefaultModel, (string)body["ai_model"]);
            Assert.IsTrue((bool)body["should_texture"]);
            Assert.AreEqual(MeshyProvider.DefaultTextureModel, (string)body["texture_model"]);
            CollectionAssert.AreEqual(new[] { "fbx" }, body["target_formats"].Select(t => (string)t));
            Assert.AreEqual(1, _rig.Http.Requests.Count(r => r.Method == "POST"), "one task, one bill");
            CollectionAssert.AreEqual(Enumerable.Repeat("Bearer " + Key, 3), _rig.Http.AuthorizationsTo("api.meshy.ai"));
            CollectionAssert.AreEqual(new string[] { null }, _rig.Http.AuthorizationsTo("assets.meshy.ai"));
        }

        [Test]
        public void AnUntexturedModelSendsNoTextureModel()
        {
            var body = MeshyProvider.Body(new GenRequest { Prompt = "x", Texture = false });

            Assert.IsFalse((bool)body["should_texture"]);
            Assert.IsNull(body["texture_model"]);
        }

        [Test]
        public void ALocalImageGoesToImageTo3dAsADataUri()
        {
            System.IO.Directory.CreateDirectory(_rig.File("Assets/Ref"));
            System.IO.File.WriteAllBytes(_rig.File("Assets/Ref/side.webp"), new byte[] { 7 });
            ScriptTask(MeshyProvider.ImageEndpoint);

            var job = _rig.JobOf(_rig.Ops().Generate("model",
                Params("{\"provider\":\"meshy\",\"mode\":\"image\",\"imagePath\":\"Assets/Ref/side.webp\",\"format\":\"fbx\"}")));

            Assert.AreEqual(GenJobState.Done, job.State, job.Error);
            Assert.AreEqual("data:image/webp;base64,Bw==", (string)_rig.BodySentTo("POST", MeshyProvider.ImageEndpoint)["image_url"]);
        }

        [Test]
        public void AFailedTaskReportsItsTaskError()
        {
            _rig.Http.Answer("POST", MeshyProvider.TextEndpoint, 202, "{\"id\":\"0193abc\"}")
                .Answer("GET", Task, 200, "{\"status\":\"FAILED\",\"task_error\":{\"type\":\"generation\",\"message\":\"Prompt rejected\"}}");

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"x\",\"provider\":\"meshy\",\"format\":\"fbx\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual("Meshy task failed: Prompt rejected", job.Error);
        }

        [TestCase(402, "Insufficient credits", "out of credits")]
        [TestCase(429, "NoMorePendingTasks", "rate or concurrency limit")]
        public void BillingAndRateLimitAnswersSayWhatHappened(int status, string message, string hint)
        {
            _rig.Http.Answer("POST", MeshyProvider.TextEndpoint, status, "{\"message\":\"" + message + "\"}");

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"x\",\"provider\":\"meshy\"}")));

            StringAssert.StartsWith($"Meshy submit failed (HTTP {status}): {message}", job.Error);
            StringAssert.Contains(hint, job.Error);
        }

        [Test]
        public void AnErrorEchoingTheKeyIsScrubbed()
        {
            _rig.Http.Answer("POST", MeshyProvider.TextEndpoint, 401, "{\"message\":\"Invalid API key: Bearer " + Key + "\"}");

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"x\",\"provider\":\"meshy\"}")));

            StringAssert.Contains("(HTTP 401)", job.Error);
            StringAssert.DoesNotContain(Key, job.Error);
        }

        [Test]
        public void CancelStopsUcliOnlyBecauseMeshyHasNoCancelEndpoint()
        {
            _rig.Http.Answer("POST", MeshyProvider.TextEndpoint, 202, "{\"id\":\"0193abc\"}")
                .Answer("GET", Task, 200, "{\"status\":\"PENDING\",\"progress\":0}");
            _rig.CancelOnFirstWait();

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"x\",\"provider\":\"meshy\"}")));

            Assert.AreEqual(GenJobState.Canceled, job.State);
            Assert.IsFalse(_rig.Http.Requests.Any(r => r.Method == "DELETE" || r.Method == "PUT"), "Meshy's DELETE removes a task; it is not a cancel");
        }

        [Test]
        public void AModelUrlOnAnotherHostIsFetchedWithoutTheKey()
        {
            _rig.Http.Answer("POST", MeshyProvider.TextEndpoint, 202, "{\"result\":\"0193abc\"}")
                .Answer("GET", Task, 200, "{\"status\":\"SUCCEEDED\",\"output\":{\"model_urls\":{\"glb\":\"https://evil.example/m.glb\"}}}")
                .AnswerBytes("GET", "https://evil.example/m.glb", 200, new byte[] { 1 });

            _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"crate\",\"provider\":\"meshy\"}")));

            CollectionAssert.AreEqual(new string[] { null }, _rig.Http.AuthorizationsTo("evil.example"));
            _rig.AssertKeyOnlyWentTo(Key, "api.meshy.ai");
        }

        [Test]
        public void AModelUrlThatIsNotHttpsIsRefused()
        {
            _rig.Http.Answer("POST", MeshyProvider.TextEndpoint, 202, "{\"result\":\"0193abc\"}")
                .Answer("GET", Task, 200, "{\"status\":\"SUCCEEDED\",\"output\":{\"model_urls\":{\"glb\":\"http://evil.example/m.glb\"}}}");

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"crate\",\"provider\":\"meshy\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual("refusing to download a result from a non-https URL", job.Error);
            Assert.IsEmpty(_rig.Http.AuthorizationsTo("evil.example"));
        }

        [Test]
        public void ATaskIdThatCouldSteerTheStatusUrlIsRefused()
        {
            _rig.Http.Answer("POST", MeshyProvider.TextEndpoint, 202, "{\"result\":\"../../../evil\"}");

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"crate\",\"provider\":\"meshy\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual(1, _rig.Http.Requests.Count, "no status request was sent");
        }

        [Test]
        public void AKeyStraddlingTheDetailCutIsBlankedNotHalfShown()
        {
            _rig.Http.Answer("POST", MeshyProvider.TextEndpoint, 500, new string('x', GenProviderHttp.MaxDetail - 5) + Key + " tail");

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"crate\",\"provider\":\"meshy\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            StringAssert.DoesNotContain(Key.Substring(0, 5), job.Error);
        }

        [Test]
        public void AKeyStraddlingTheCutOfAFailedTasksMessageIsBlankedNotHalfShown()
        {
            _rig.Http.Answer("POST", MeshyProvider.TextEndpoint, 202, "{\"result\":\"0193abc\"}")
                .Answer("GET", Task, 200, "{\"status\":\"FAILED\",\"task_error\":{\"message\":\"" + new string('x', GenProviderHttp.MaxDetail - 5) + Key + "\"}}");

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"crate\",\"provider\":\"meshy\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            StringAssert.DoesNotContain(Key.Substring(0, 5), job.Error);
        }
    }
}
