using System.Linq;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// What `gen image|audio|model|import` check before calling a provider (MCP's error texts), and the runner's own
    /// rules: timeout, https-only downloads, the result-type allowlist, no transport means no call.
    /// </summary>
    public class GenStartOpsTests
    {
        private const string FalKey = "fal-fake-key-1111222233334444";
        private const string Requests = "https://queue.fal.run/fal-ai/flux-2/requests/req123";

        private GenTestRig _rig;

        [SetUp]
        public void SetUp() => _rig = new GenTestRig(("fal", FalKey), ("tripo", "tsk_fake-key-3333444455556666"));

        [TearDown]
        public void TearDown() => _rig.Dispose();

        private UcliToolResult Generate(string family, string json) => _rig.Ops().Generate(family, JObject.Parse(json));

        [TestCase("image", "{\"provider\":\"meshy\",\"prompt\":\"x\"}", "Unknown image provider 'meshy'.")]
        [TestCase("audio", "{\"provider\":\"openrouter\",\"prompt\":\"x\"}", "Unknown audio provider 'openrouter'.")]
        [TestCase("model", "{\"provider\":\"fal\",\"prompt\":\"x\"}", "Unknown model provider 'fal'.")]
        [TestCase("image", "{}", "'prompt' is required for text mode.")]
        [TestCase("model", "{\"mode\":\"text\"}", "'prompt' is required for text mode.")]
        [TestCase("audio", "{\"prompt\":\"  \"}", "'prompt' is required for audio generation.")]
        [TestCase("image", "{\"mode\":\"image\"}", "image mode requires 'image_url' or 'image_path'.")]
        [TestCase("image", "{\"mode\":\"sketch\",\"prompt\":\"x\"}", "'mode' must be 'text' or 'image'.")]
        [TestCase("image", "{\"mode\":\"image\",\"imagePath\":\"Assets/missing.png\"}", "Source image not found: Assets/missing.png")]
        [TestCase("image", "{\"mode\":\"image\",\"imagePath\":\"Assets/../secret.png\"}", "image_path must point to a file under the project's Assets folder.")]
        [TestCase("image", "{\"prompt\":\"x\",\"outputFolder\":\"Packages/x\"}", "'output_folder' must resolve under the project's Assets folder.")]
        [TestCase("model", "{\"prompt\":\"x\",\"format\":\"usdz\"}", "Unsupported model format 'usdz'. Use glb, fbx or obj.")]
        public void ABadRequestFailsBeforeAnyCall(string family, string json, string error)
        {
            var result = Generate(family, json);

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual(error, result.Error);
            Assert.IsEmpty(_rig.Http.Requests);
            Assert.AreEqual("{\"jobs\":[]}", _rig.Jobs.ToJson(), "no job is started");
        }

        [Test]
        public void AMissingKeyNamesWhereToPutItAndSendsNothing()
        {
            var result = Generate("model", "{\"provider\":\"meshy\",\"prompt\":\"x\"}");

            Assert.AreEqual(GenProviders.MissingKeyMessage("meshy"), result.Error);
            Assert.IsEmpty(_rig.Http.Requests);
        }

        [Test]
        public void ImportChecksItsUidAndKey()
        {
            Assert.AreEqual("'uid' is required for import.", _rig.Ops().Import(new JObject()).Error);
            Assert.AreEqual(GenProviders.MissingKeyMessage("sketchfab"), _rig.Ops().Import(JObject.Parse("{\"uid\":\"abc123\"}")).Error);
        }

        [Test]
        public void WithoutATransportNoProviderIsCalled()
        {
            var ops = new GenStartOps(() => new KeyStore(new FakeKeySource(("fal", FalKey))), () => _rig.Jobs, () => _rig.Queries, _rig.Backend, null);

            Assert.AreEqual(GenStartOps.NoTransportError, ops.Generate("image", JObject.Parse("{\"prompt\":\"x\"}")).Error);
        }

        [Test]
        public void AJobThatOutlivesTheTimeoutFails()
        {
            _rig.SecondsPerReading = 400;
            _rig.Http.Answer("POST", "https://queue.fal.run/fal-ai/flux-2", 200, "{\"request_id\":\"req123\",\"response_url\":\"" + Requests + "\"}")
                .Answer("GET", Requests + "/status", 200, "{\"status\":\"IN_PROGRESS\"}")
                .Answer("PUT", Requests + "/cancel", 200, "{\"status\":\"OK\"}");

            var job = _rig.JobOf(Generate("image", "{\"prompt\":\"x\"}"));

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual("Timed out after 600s.", job.Error);
            Assert.IsTrue(_rig.Http.Requests.Any(r => r.Method == "PUT"), "a timed-out fal request is canceled at fal too");
        }

        [Test]
        public void AResultOverPlainHttpIsNotFetched()
        {
            _rig.Http.Answer("POST", "https://queue.fal.run/fal-ai/flux-2", 200, "{\"request_id\":\"req123\",\"response_url\":\"" + Requests + "\"}")
                .Answer("GET", Requests + "/status", 200, "{\"status\":\"COMPLETED\"}")
                .Answer("GET", Requests, 200, "{\"images\":[{\"url\":\"http://cdn.example/x.png\"}]}");

            var job = _rig.JobOf(Generate("image", "{\"prompt\":\"x\"}"));

            Assert.AreEqual("refusing to download a result from a non-https URL", job.Error);
            Assert.IsFalse(_rig.Http.Requests.Any(r => r.Url.StartsWith("http://")));
        }

        [Test]
        public void AResultOfADisallowedTypeIsNotWritten()
        {
            const string script = "https://v3.fal.media/files/x/Evil.cs";
            _rig.Http.Answer("POST", "https://queue.fal.run/fal-ai/flux-2", 200, "{\"request_id\":\"req123\",\"response_url\":\"" + Requests + "\"}")
                .Answer("GET", Requests + "/status", 200, "{\"status\":\"COMPLETED\"}")
                .Answer("GET", Requests, 200, "{\"images\":[{\"url\":\"" + script + "\"}]}")
                .AnswerBytes("GET", script, 200, System.Text.Encoding.ASCII.GetBytes("class Evil {}"));

            var job = _rig.JobOf(Generate("image", "{\"prompt\":\"x\"}"));

            Assert.AreEqual("provider returned a disallowed file type '.cs'", job.Error);
            Assert.IsFalse(System.IO.Directory.Exists(_rig.File("Assets/Generated")));
        }

        [Test]
        public void AFailedDownloadSaysSo()
        {
            const string cdn = "https://v3.fal.media/files/x/out.png";
            _rig.Http.Answer("POST", "https://queue.fal.run/fal-ai/flux-2", 200, "{\"request_id\":\"req123\",\"response_url\":\"" + Requests + "\"}")
                .Answer("GET", Requests + "/status", 200, "{\"status\":\"COMPLETED\"}")
                .Answer("GET", Requests, 200, "{\"images\":[{\"url\":\"" + cdn + "\"}]}")
                .Answer("GET", cdn, 404, "gone");

            Assert.AreEqual("Download failed (HTTP 404).", _rig.JobOf(Generate("image", "{\"prompt\":\"x\"}")).Error);
        }

        [Test]
        public void TheKeyIsNeverOnTheJobOrInTheSessionCopy()
        {
            _rig.Http.Answer("POST", "https://queue.fal.run/fal-ai/flux-2", 500, "{\"detail\":\"boom " + FalKey + "\"}");

            Generate("image", "{\"prompt\":\"x\"}");

            StringAssert.DoesNotContain(FalKey, _rig.Jobs.ToJson());
        }

        [Test]
        public void AnImageWithAnOutputFolderAndNameLandsThere()
        {
            const string cdn = "https://v3.fal.media/files/x/out.webp";
            _rig.Http.Answer("POST", "https://queue.fal.run/fal-ai/flux-2", 200, "{\"request_id\":\"req123\",\"response_url\":\"" + Requests + "\"}")
                .Answer("GET", Requests + "/status", 200, "{\"status\":\"COMPLETED\"}")
                .Answer("GET", Requests, 200, "{\"image\":{\"url\":\"" + cdn + "\"}}")
                .AnswerBytes("GET", cdn, 200, new byte[] { 5 });

            var job = _rig.JobOf(Generate("image", "{\"prompt\":\"x\",\"name\":\"Hero Icon!\",\"outputFolder\":\"Assets/Art/Icons\"}"));

            Assert.AreEqual("Assets/Art/Icons/Hero_Icon.webp", job.AssetPath);
            CollectionAssert.Contains(_rig.Backend.Folders, "Assets/Art/Icons");
        }
    }
}
