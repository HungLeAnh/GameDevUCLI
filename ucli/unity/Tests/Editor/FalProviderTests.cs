using System.Linq;
using System.Text;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// fal (image + audio) end to end against <see cref="FakeHttpTransport"/>: submit, status, result, download, import;
    /// errors scrubbed of the key; 402 / 429 shapes; remote cancel; a queue URL on another host never gets the key.
    /// </summary>
    public class FalProviderTests
    {
        private const string Key = "fal-fake-key-1111222233334444";
        private const string Requests = "https://queue.fal.run/fal-ai/flux-2/requests/req123";
        private const string Cdn = "https://v3.fal.media/files/abc/out.png";

        private GenTestRig _rig;

        [SetUp]
        public void SetUp() => _rig = new GenTestRig(("fal", Key));

        [TearDown]
        public void TearDown() => _rig.Dispose();

        private static string Submitted(string requests) =>
            $"{{\"request_id\":\"req123\",\"response_url\":\"{requests}\",\"status_url\":\"{requests}/status\",\"cancel_url\":\"{requests}/cancel\"}}";

        private void ScriptImage()
        {
            _rig.Http.Answer("POST", "https://queue.fal.run/fal-ai/flux-2", 200, Submitted(Requests))
                .Answer("GET", Requests + "/status", 200, "{\"status\":\"IN_QUEUE\"}")
                .Answer("GET", Requests + "/status", 200, "{\"status\":\"IN_PROGRESS\"}")
                .Answer("GET", Requests + "/status", 200, "{\"status\":\"COMPLETED\"}")
                .Answer("GET", Requests, 200, "{\"images\":[{\"url\":\"" + Cdn + "\",\"content_type\":\"image/png\"}]}")
                .AnswerBytes("GET", Cdn, 200, Encoding.ASCII.GetBytes("PNGDATA"));
        }

        [Test]
        public void AnImageRunsFromSubmitToAnImportedSprite()
        {
            ScriptImage();

            var started = _rig.Ops().Generate("image", JObject.Parse("{\"prompt\":\"red cube\",\"width\":512,\"height\":768}"));

            Assert.AreEqual("Image generation started with 'fal'. Poll the status action with this job_id.", started.Message);
            Assert.AreEqual("gen.image-status", started.PendingJob.PollType);
            Assert.AreEqual(2.0, started.PendingJob.IntervalS);
            Assert.AreEqual("pending", (string)started.Data["status"]);
            Assert.AreEqual("fal", (string)started.Data["provider"]);
            var job = _rig.JobOf(started);
            Assert.AreEqual(GenJobState.Done, job.State, job.Error);
            Assert.AreEqual("Assets/Generated/Images/red_cube.png", job.AssetPath);
            Assert.AreEqual("PNGDATA", System.IO.File.ReadAllText(_rig.File(job.AssetPath)));
            Assert.AreEqual((job.AssetPath, true, false), _rig.Backend.ImageSettings.Single());
            var body = _rig.BodySentTo("POST", "https://queue.fal.run/fal-ai/flux-2");
            Assert.AreEqual("red cube", (string)body["prompt"]);
            Assert.AreEqual(1, (int)body["num_images"]);
            Assert.AreEqual(512, (int)body["image_size"]["width"]);
            CollectionAssert.AreEqual(Enumerable.Repeat("Key " + Key, 5), _rig.Http.AuthorizationsTo("queue.fal.run"));
            CollectionAssert.AreEqual(new string[] { null }, _rig.Http.AuthorizationsTo("v3.fal.media"));
            _rig.AssertKeyOnlyWentTo(Key, "queue.fal.run");
        }

        [Test]
        public void TheDoneStatusMatchesMcp()
        {
            ScriptImage();
            var started = _rig.Ops().Generate("image", JObject.Parse("{\"prompt\":\"red cube\"}"));

            var status = new GenOps(() => null, () => _rig.Jobs, _rig.Backend).Status("image", new JObject { ["job_id"] = started.PendingJob.JobId });

            Assert.AreEqual("Image generated: Assets/Generated/Images/red_cube.png", status.Message);
            Assert.AreEqual("done", (string)status.Data["state"]);
            Assert.AreEqual(1f, (float)status.Data["progress"]);
            Assert.IsNotEmpty((string)status.Data["asset_guid"]);
        }

        [Test]
        public void ALocalReferenceImageGoesToTheEditEndpointAsADataUri()
        {
            System.IO.Directory.CreateDirectory(_rig.File("Assets/Ref"));
            System.IO.File.WriteAllBytes(_rig.File("Assets/Ref/in.png"), new byte[] { 1, 2, 3 });
            ScriptImage();
            _rig.Http.Answer("POST", "https://queue.fal.run/fal-ai/flux-2/edit", 200, Submitted(Requests));

            var started = _rig.Ops().Generate("image", JObject.Parse("{\"prompt\":\"make it blue\",\"mode\":\"image\",\"imagePath\":\"Assets/Ref/in.png\"}"));

            Assert.AreEqual(GenJobState.Done, _rig.JobOf(started).State, _rig.JobOf(started).Error);
            var body = _rig.BodySentTo("POST", "https://queue.fal.run/fal-ai/flux-2/edit");
            Assert.AreEqual("data:image/png;base64,AQID", (string)body["image_urls"][0]);
            Assert.IsNull(body["image_size"]);
        }

        [Test]
        public void AudioSendsTheModelsDurationFieldAndKeepsTheResultsExtension()
        {
            const string requests = "https://queue.fal.run/cassetteai/sound-effects-generator/requests/req123";
            const string mp3 = "https://v3.fal.media/files/x/boom.mp3";
            _rig.Http.Answer("POST", "https://queue.fal.run/cassetteai/sound-effects-generator", 200, Submitted(requests))
                .Answer("GET", requests + "/status", 200, "{\"status\":\"COMPLETED\"}")
                .Answer("GET", requests, 200, "{\"audio_file\":{\"url\":\"" + mp3 + "\"}}")
                .AnswerBytes("GET", mp3, 200, new byte[] { 9, 9 });

            var started = _rig.Ops().Generate("audio", JObject.Parse(
                "{\"prompt\":\"boom\",\"model\":\"cassetteai/sound-effects-generator\",\"duration\":95,\"name\":\"Boom SFX\"}"));

            Assert.AreEqual("Audio generation started with 'fal'. Poll the status action with this job_id.", started.Message);
            Assert.AreEqual(3.0, started.PendingJob.IntervalS);
            var job = _rig.JobOf(started);
            Assert.AreEqual(GenJobState.Done, job.State, job.Error);
            Assert.AreEqual("Assets/Generated/Audio/Boom_SFX.mp3", job.AssetPath);
            Assert.AreEqual(job.AssetPath, _rig.Backend.AudioSettings.Single());
            Assert.AreEqual(30, (int)_rig.BodySentTo("POST", "https://queue.fal.run/cassetteai/sound-effects-generator")["duration"]);
        }

        [TestCase(0f, 30)]
        [TestCase(12.9f, 12)]
        [TestCase(500f, 190)]
        public void StableAudioAlwaysGetsABoundedDuration(float asked, int sent)
        {
            Assert.AreEqual(sent, (int)FalProvider.AudioBody(FalProvider.DefaultAudioModel, "x", asked)["seconds_total"]);
        }

        [Test]
        public void LyriaIsPromptOnly()
        {
            Assert.AreEqual("{\"prompt\":\"x\"}", FalProvider.AudioBody("fal-ai/lyria2", "x", 20f).ToString(Newtonsoft.Json.Formatting.None));
        }

        [Test]
        public void ARejectedKeyFailsTheJobWithTheKeyScrubbed()
        {
            _rig.Http.Answer("POST", "https://queue.fal.run/fal-ai/flux-2", 401, "{\"detail\":\"Invalid key " + Key + "\"}");

            var job = _rig.JobOf(_rig.Ops().Generate("image", JObject.Parse("{\"prompt\":\"red cube\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            StringAssert.Contains("fal submit failed (HTTP 401): Invalid key [redacted]", job.Error);
            StringAssert.Contains("check it", job.Error);
            StringAssert.DoesNotContain(Key, job.Error);
            StringAssert.DoesNotContain(Key, _rig.Jobs.ToJson());
        }

        [TestCase(402, "out of credits")]
        [TestCase(429, "rate or concurrency limit")]
        public void BillingAndRateLimitAnswersSayWhatHappened(int status, string hint)
        {
            _rig.Http.Answer("POST", "https://queue.fal.run/fal-ai/flux-2", status, "{\"detail\":\"nope\",\"error_type\":\"x\"}");

            var job = _rig.JobOf(_rig.Ops().Generate("image", JObject.Parse("{\"prompt\":\"red cube\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            StringAssert.StartsWith($"fal submit failed (HTTP {status}): nope", job.Error);
            StringAssert.Contains(hint, job.Error);
        }

        [Test]
        public void ACompletedRequestWithAnErrorFails()
        {
            _rig.Http.Answer("POST", "https://queue.fal.run/fal-ai/flux-2", 200, Submitted(Requests))
                .Answer("GET", Requests + "/status", 200, "{\"status\":\"COMPLETED\",\"error\":\"NSFW content detected\",\"error_type\":\"content_policy_violation\"}");

            var job = _rig.JobOf(_rig.Ops().Generate("image", JObject.Parse("{\"prompt\":\"red cube\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual("fal task failed: NSFW content detected", job.Error);
        }

        [Test]
        public void AQueueUrlOnAnotherHostNeverGetsTheKey()
        {
            _rig.Http.Answer("POST", "https://queue.fal.run/fal-ai/flux-2", 200,
                "{\"request_id\":\"req123\",\"response_url\":\"https://evil.example/r\",\"status_url\":\"https://evil.example/r/status\"}");

            var job = _rig.JobOf(_rig.Ops().Generate("image", JObject.Parse("{\"prompt\":\"red cube\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            StringAssert.Contains("refusing to send a key to host 'evil.example'", job.Error);
            Assert.IsEmpty(_rig.Http.AuthorizationsTo("evil.example"));
            Assert.IsFalse(_rig.Http.Requests.Any(r => r.Url.Contains("evil.example")));
        }

        [Test]
        public void CancelStopsTheJobAndCancelsTheQueueRequest()
        {
            _rig.Http.Answer("POST", "https://queue.fal.run/fal-ai/flux-2", 200, Submitted(Requests))
                .Answer("GET", Requests + "/status", 200, "{\"status\":\"IN_QUEUE\"}")
                .Answer("PUT", Requests + "/cancel", 202, "{\"status\":\"CANCELLATION_REQUESTED\"}");
            _rig.CancelOnFirstWait();

            var started = _rig.Ops().Generate("image", JObject.Parse("{\"prompt\":\"red cube\"}"));

            Assert.AreEqual(GenJobState.Canceled, _rig.JobOf(started).State);
            Assert.IsTrue(_rig.Http.Requests.Any(r => r.Method == "PUT" && r.Url == Requests + "/cancel"));
            Assert.AreEqual("Key " + Key, _rig.Http.Requests.Last(r => r.Method == "PUT").Headers["Authorization"]);
        }
    }
}
