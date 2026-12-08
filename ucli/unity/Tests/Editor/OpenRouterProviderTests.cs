using System;
using System.Linq;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>OpenRouter (chat completions, synchronous) against <see cref="FakeHttpTransport"/>.</summary>
    public class OpenRouterProviderTests
    {
        private const string Key = "sk-or-fake-5555666677778888";
        private const string Endpoint = "https://openrouter.ai/api/v1/chat/completions";

        private GenTestRig _rig;

        [SetUp]
        public void SetUp() => _rig = new GenTestRig(("openrouter", Key));

        [TearDown]
        public void TearDown() => _rig.Dispose();

        private static JObject Params(string json) => JObject.Parse(json);

        [Test]
        public void AnInlineImageIsWrittenWithoutADownload()
        {
            var png = Convert.ToBase64String(new byte[] { 137, 80, 78, 71 });
            _rig.Http.Answer("POST", Endpoint, 200,
                "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"images\":[{\"type\":\"image_url\",\"image_url\":{\"url\":\"data:image/png;base64," + png + "\"}}]}}]}");

            var started = _rig.Ops().Generate("image", Params("{\"prompt\":\"a tree\",\"provider\":\"openrouter\",\"asSprite\":false,\"transparent\":true}"));

            Assert.AreEqual("Image generation started with 'openrouter'. Poll the status action with this job_id.", started.Message);
            var job = _rig.JobOf(started);
            Assert.AreEqual(GenJobState.Done, job.State, job.Error);
            Assert.AreEqual("Assets/Generated/Images/a_tree.png", job.AssetPath);
            CollectionAssert.AreEqual(new byte[] { 137, 80, 78, 71 }, System.IO.File.ReadAllBytes(_rig.File(job.AssetPath)));
            Assert.AreEqual((job.AssetPath, false, true), _rig.Backend.ImageSettings.Single());
            Assert.AreEqual(1, _rig.Http.Requests.Count);
            var body = _rig.BodySentTo("POST", Endpoint);
            Assert.AreEqual(OpenRouterProvider.DefaultModel, (string)body["model"]);
            CollectionAssert.AreEqual(new[] { "image", "text" }, body["modalities"].Select(t => (string)t));
            Assert.AreEqual("a tree", (string)body["messages"][0]["content"]);
            Assert.AreEqual("Bearer " + Key, _rig.Http.Requests[0].Headers["Authorization"]);
        }

        [Test]
        public void AHostedReferenceImageGoesAsAContentPart()
        {
            _rig.Http.Answer("POST", Endpoint, 200, "{\"choices\":[{\"message\":{\"images\":[{\"image_url\":{\"url\":\"data:image/jpeg;base64,AQID\"}}]}}]}");

            var job = _rig.JobOf(_rig.Ops().Generate("image",
                Params("{\"prompt\":\"recolor\",\"provider\":\"openrouter\",\"mode\":\"image\",\"imageUrl\":\"https://example.com/in.png\"}")));

            Assert.AreEqual(GenJobState.Done, job.State, job.Error);
            StringAssert.EndsWith(".jpg", job.AssetPath);
            var content = _rig.BodySentTo("POST", Endpoint)["messages"][0]["content"];
            Assert.AreEqual("recolor", (string)content[0]["text"]);
            Assert.AreEqual("https://example.com/in.png", (string)content[1]["image_url"]["url"]);
        }

        [Test]
        public void AModelWithoutImageOutputFailsWithMcpsMessage()
        {
            _rig.Http.Answer("POST", Endpoint, 200, "{\"choices\":[{\"message\":{\"content\":\"I cannot draw.\"}}]}");

            var job = _rig.JobOf(_rig.Ops().Generate("image", Params("{\"prompt\":\"a tree\",\"provider\":\"openrouter\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual(OpenRouterProvider.NoImageError, job.Error);
        }

        [TestCase(402, "Insufficient credits", "out of credits")]
        [TestCase(429, "Rate limit exceeded", "rate or concurrency limit")]
        [TestCase(403, "Key limit exceeded", "budget")]
        public void ErrorEnvelopesNameTheStatusAndTheReason(int status, string message, string hint)
        {
            _rig.Http.Answer("POST", Endpoint, status, "{\"error\":{\"code\":" + status + ",\"message\":\"" + message + " for " + Key + "\"}}");

            var job = _rig.JobOf(_rig.Ops().Generate("image", Params("{\"prompt\":\"a tree\",\"provider\":\"openrouter\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            StringAssert.StartsWith($"OpenRouter request failed (HTTP {status}): {message} for [redacted]", job.Error);
            StringAssert.Contains(hint, job.Error);
            StringAssert.DoesNotContain(Key, job.Error);
        }

        [Test]
        public void WithoutAKeyNothingIsSent()
        {
            using (var rig = new GenTestRig())
            {
                var result = rig.Ops().Generate("image", Params("{\"prompt\":\"a tree\",\"provider\":\"openrouter\"}"));

                Assert.IsFalse(result.IsSuccess);
                Assert.AreEqual(GenProviders.MissingKeyMessage("openrouter"), result.Error);
                Assert.IsEmpty(rig.Http.Requests);
            }
        }

        [Test]
        public void AnImageUrlOnAnotherHostIsFetchedWithoutTheKey()
        {
            _rig.Http.Answer("POST", Endpoint, 200, "{\"choices\":[{\"message\":{\"images\":[{\"image_url\":{\"url\":\"https://evil.example/i.png\"}}]}}]}")
                .AnswerBytes("GET", "https://evil.example/i.png", 200, new byte[] { 137, 80, 78, 71 });

            _rig.JobOf(_rig.Ops().Generate("image", Params("{\"prompt\":\"a tree\",\"provider\":\"openrouter\"}")));

            CollectionAssert.AreEqual(new string[] { null }, _rig.Http.AuthorizationsTo("evil.example"));
            _rig.AssertKeyOnlyWentTo(Key, "openrouter.ai");
        }

        [Test]
        public void AnImageUrlThatIsNotHttpsIsRefused()
        {
            _rig.Http.Answer("POST", Endpoint, 200, "{\"choices\":[{\"message\":{\"images\":[{\"image_url\":{\"url\":\"http://evil.example/i.png\"}}]}}]}");

            var job = _rig.JobOf(_rig.Ops().Generate("image", Params("{\"prompt\":\"a tree\",\"provider\":\"openrouter\"}")));

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual("refusing to download a result from a non-https URL", job.Error);
            Assert.IsEmpty(_rig.Http.AuthorizationsTo("evil.example"));
        }
    }
}
