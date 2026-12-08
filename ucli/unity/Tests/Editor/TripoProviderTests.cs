using System.Linq;
using System.Text;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>Tripo (v3 only) against <see cref="FakeHttpTransport"/>; Tripo is the default model provider.</summary>
    public class TripoProviderTests
    {
        private const string Key = "tsk_fake-key-3333444455556666";
        private const string Text = TripoProvider.Base + "/generation/text-to-model";
        private const string Image = TripoProvider.Base + "/generation/image-to-model";
        private const string Task = TripoProvider.Base + "/tasks/task_abc";
        private const string Glb = "https://tripo-data.rg1.data.tripo3d.com/out/model.glb?auth=1";

        private GenTestRig _rig;

        [SetUp]
        public void SetUp()
        {
            _rig = new GenTestRig(("tripo", Key));
            _rig.Backend.GltfAvailable = true;
        }

        [TearDown]
        public void TearDown() => _rig.Dispose();

        private static JObject Params(string json) => JObject.Parse(json);

        private void ScriptTask(string submitUrl)
        {
            _rig.Http.Answer("POST", submitUrl, 200, "{\"code\":0,\"data\":{\"task_id\":\"task_abc\"}}")
                .Answer("GET", Task, 200, "{\"code\":0,\"data\":{\"task_id\":\"task_abc\",\"status\":\"queued\",\"progress\":0}}")
                .Answer("GET", Task, 200, "{\"code\":0,\"data\":{\"status\":\"running\",\"progress\":55}}")
                .Answer("GET", Task, 200, "{\"code\":0,\"data\":{\"status\":\"success\",\"progress\":100,\"output\":{\"model_url\":\"" + Glb + "\"}}}")
                .AnswerBytes("GET", Glb, 200, new byte[] { 0x67, 0x6c, 0x54, 0x46 });
        }

        [Test]
        public void TextToModelOnV3IsTheDefaultModelProvider()
        {
            ScriptTask(Text);

            var started = _rig.Ops().Generate("model", Params("{\"prompt\":\"a robot\"}"));

            Assert.AreEqual("3D generation started with 'tripo'. Poll the status action with this job_id.", started.Message);
            var job = _rig.JobOf(started);
            Assert.AreEqual(GenJobState.Done, job.State, job.Error);
            Assert.AreEqual("Assets/Generated/Models/a_robot.glb", job.AssetPath);
            var body = _rig.BodySentTo("POST", Text);
            Assert.AreEqual("a robot", (string)body["prompt"]);
            Assert.AreEqual(TripoProvider.DefaultModel, (string)body["model"]);
            Assert.IsTrue((bool)body["texture"]);
            Assert.IsTrue((bool)body["pbr"]);
            Assert.IsFalse(_rig.Http.Requests.Any(r => r.Url.Contains("api.tripo3d.ai/v2")), "the v2 API is not used");
            CollectionAssert.AreEqual(Enumerable.Repeat("Bearer " + Key, 4), _rig.Http.AuthorizationsTo(TripoProvider.Host));
            CollectionAssert.AreEqual(new string[] { null }, _rig.Http.AuthorizationsTo("tripo-data.rg1.data.tripo3d.com"));
        }

        [Test]
        public void ALocalImageIsUploadedAndItsFileTokenSubmitted()
        {
            System.IO.Directory.CreateDirectory(_rig.File("Assets/Ref"));
            System.IO.File.WriteAllBytes(_rig.File("Assets/Ref/front.jpg"), new byte[] { 0xFF, 0xD8 });
            _rig.Http.Answer("POST", TripoProvider.Base + "/files", 200, "{\"code\":0,\"data\":{\"file_token\":\"file_123\"}}");
            ScriptTask(Image);

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"mode\":\"image\",\"imagePath\":\"Assets/Ref/front.jpg\"}")));

            Assert.AreEqual(GenJobState.Done, job.State, job.Error);
            Assert.AreEqual("file_123", (string)_rig.BodySentTo("POST", Image)["input"]);
            var upload = _rig.Http.Requests.Single(r => r.Url == TripoProvider.Base + "/files");
            StringAssert.StartsWith("multipart/form-data; boundary=", upload.ContentType);
            var text = Encoding.UTF8.GetString(upload.Body);
            StringAssert.Contains("Content-Disposition: form-data; name=\"file\"; filename=\"front.jpg\"", text);
            StringAssert.Contains("Content-Type: image/jpeg", text);
        }

        [Test]
        public void AWebpUploadIsRefusedBeforeAnyCall()
        {
            System.IO.Directory.CreateDirectory(_rig.File("Assets/Ref"));
            System.IO.File.WriteAllBytes(_rig.File("Assets/Ref/front.webp"), new byte[] { 1 });

            var result = _rig.Ops().Generate("model", Params("{\"mode\":\"image\",\"imagePath\":\"Assets/Ref/front.webp\"}"));

            Assert.AreEqual("Tripo uploads accept .png, .jpg or .jpeg only.", result.Error);
            Assert.IsEmpty(_rig.Http.Requests);
        }

        [Test]
        public void TripoOnlyReturnsGlb()
        {
            var result = _rig.Ops().Generate("model", Params("{\"prompt\":\"a robot\",\"format\":\"fbx\"}"));

            StringAssert.StartsWith("Tripo returns .glb only", result.Error);
        }

        [Test]
        public void AnInsufficientBalanceEnvelopeNamesTheCode()
        {
            _rig.Http.Answer("POST", Text, 403,
                "{\"code\":2010,\"status\":\"error\",\"message\":\"Insufficient balance\",\"suggestion\":\"Top up your account.\",\"request_id\":\"r1\"}");

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"a robot\"}")));

            StringAssert.StartsWith("Tripo submit failed (HTTP 403): Insufficient balance [code 2010] Top up your account.", job.Error);
        }

        [Test]
        public void ARateLimitEnvelopeSaysSo()
        {
            _rig.Http.Answer("POST", Text, 429, "{\"code\":2000,\"status\":\"error\",\"message\":\"Too many concurrent tasks\"}");

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"a robot\"}")));

            StringAssert.Contains("(HTTP 429)", job.Error);
            StringAssert.Contains("rate or concurrency limit", job.Error);
        }

        [Test]
        public void ANonZeroCodeOnA200IsAFailureToo()
        {
            _rig.Http.Answer("POST", Text, 200, "{\"code\":1004,\"message\":\"bad prompt for key " + Key + "\"}");

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"a robot\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            StringAssert.StartsWith("Tripo submit failed (code 1004)", job.Error);
            StringAssert.DoesNotContain(Key, job.Error);
        }

        [Test]
        public void AFailedTaskReportsTripoErrorMessage()
        {
            _rig.Http.Answer("POST", Text, 200, "{\"code\":0,\"data\":{\"task_id\":\"task_abc\"}}")
                .Answer("GET", Task, 200, "{\"code\":0,\"data\":{\"status\":\"failed\",\"error_code\":2003,\"error_message\":\"Generation failed\"}}");

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"a robot\"}")));

            Assert.AreEqual("Tripo task failed: Generation failed (code 2003)", job.Error);
        }

        [Test]
        public void AnUndocumentedStatusFailsInsteadOfPollingToTheTimeout()
        {
            _rig.Http.Answer("POST", Text, 200, "{\"code\":0,\"data\":{\"task_id\":\"task_abc\"}}")
                .Answer("GET", Task, 200, "{\"code\":0,\"data\":{\"status\":\"banned\"}}");

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"a robot\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual(2, _rig.Http.Requests.Count);
        }

        [Test]
        public void AModelUrlOnAnotherHostIsFetchedWithoutTheKey()
        {
            _rig.Http.Answer("POST", Text, 200, "{\"code\":0,\"data\":{\"task_id\":\"task_abc\"}}")
                .Answer("GET", Task, 200, "{\"code\":0,\"data\":{\"status\":\"success\",\"output\":{\"model_url\":\"https://evil.example/m.glb\"}}}")
                .AnswerBytes("GET", "https://evil.example/m.glb", 200, new byte[] { 1 });

            _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"a robot\"}")));

            CollectionAssert.AreEqual(new string[] { null }, _rig.Http.AuthorizationsTo("evil.example"));
            _rig.AssertKeyOnlyWentTo(Key, TripoProvider.Host);
        }

        [Test]
        public void AModelUrlThatIsNotHttpsIsRefused()
        {
            _rig.Http.Answer("POST", Text, 200, "{\"code\":0,\"data\":{\"task_id\":\"task_abc\"}}")
                .Answer("GET", Task, 200, "{\"code\":0,\"data\":{\"status\":\"success\",\"output\":{\"model_url\":\"http://evil.example/m.glb\"}}}");

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"a robot\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual("refusing to download a result from a non-https URL", job.Error);
            Assert.IsEmpty(_rig.Http.AuthorizationsTo("evil.example"));
        }

        [Test]
        public void ATaskIdThatCouldSteerTheStatusUrlIsRefused()
        {
            _rig.Http.Answer("POST", Text, 200, "{\"code\":0,\"data\":{\"task_id\":\"../../evil\"}}");

            var job = _rig.JobOf(_rig.Ops().Generate("model", Params("{\"prompt\":\"a robot\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual(1, _rig.Http.Requests.Count, "no status request was sent");
        }
    }
}
