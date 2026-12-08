using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// Redirects never carry a key, and a result download follows redirects only to https, one hop at a time; a download
    /// is capped in size. Driven through Meshy (any provider's download goes the same way) and <see cref="FakeHttpTransport"/>.
    /// </summary>
    public class GenDownloadTests
    {
        private const string Key = "msy-fake-key-9999000011112222";
        private const string Task = "https://api.meshy.ai/openapi/v2/tasks/0193abc";
        private const string File = "https://assets.meshy.ai/0193abc/model.fbx?Expires=1";

        private GenTestRig _rig;

        [SetUp]
        public void SetUp() => _rig = new GenTestRig(("meshy", Key));

        [TearDown]
        public void TearDown() => _rig.Dispose();

        private void ScriptTaskTo(string resultUrl)
        {
            _rig.Http.Answer("POST", MeshyProvider.TextEndpoint, 202, "{\"result\":\"0193abc\"}")
                .Answer("GET", Task, 200, "{\"status\":\"SUCCEEDED\",\"progress\":100,\"output\":{\"model_urls\":{\"fbx\":\"" + resultUrl + "\"}}}");
        }

        private GenJob Generate() =>
            _rig.JobOf(_rig.Ops().Generate("model", JObject.Parse("{\"prompt\":\"crate\",\"provider\":\"meshy\",\"format\":\"fbx\"}")));

        [Test]
        public void ARequestCarryingAKeyNeverFollowsARedirect()
        {
            ScriptTaskTo(File);
            _rig.Http.AnswerBytes("GET", File, 200, new byte[] { 1, 2, 3 });

            Assert.AreEqual(GenJobState.Done, Generate().State);

            var keyed = _rig.Http.Requests.Where(r => r.Headers.ContainsKey("Authorization")).ToList();
            Assert.AreEqual(2, keyed.Count);
            Assert.IsTrue(keyed.All(r => !r.FollowRedirects && !r.MayRedirect));
        }

        [Test]
        public void AnAuthorizationHeaderAloneStopsRedirectsAtTheTransport()
        {
            var request = GenHttpRequest.Get("https://api.meshy.ai/x");
            Assert.IsTrue(request.MayRedirect);

            request.Headers["Authorization"] = "Bearer " + Key;

            Assert.IsTrue(request.FollowRedirects);
            Assert.IsFalse(request.MayRedirect);
        }

        [Test]
        public void ADownloadFollowsAnHttpsRedirectItselfAndSendsNoKey()
        {
            ScriptTaskTo(File);
            _rig.Http.AnswerRedirect("GET", File, 302, "https://cdn.example/m.fbx")
                .AnswerBytes("GET", "https://cdn.example/m.fbx", 200, new byte[] { 1, 2, 3 });

            var job = Generate();

            Assert.AreEqual(GenJobState.Done, job.State, job.Error);
            CollectionAssert.AreEqual(new string[] { null }, _rig.Http.AuthorizationsTo("cdn.example"));
            Assert.IsTrue(_rig.Http.Requests.Where(r => !r.Headers.ContainsKey("Authorization")).All(r => !r.MayRedirect),
                "each hop is checked here, not followed by the transport");
            _rig.AssertKeyOnlyWentTo(Key, "api.meshy.ai");
        }

        [Test]
        public void ARelativeRedirectIsResolvedAgainstTheUrlThatSentIt()
        {
            ScriptTaskTo(File);
            _rig.Http.AnswerRedirect("GET", File, 307, "/moved/model.fbx")
                .AnswerBytes("GET", "https://assets.meshy.ai/moved/model.fbx", 200, new byte[] { 1 });

            Assert.AreEqual(GenJobState.Done, Generate().State);
        }

        [Test]
        public void ARedirectToHttpIsRefusedAndNotFetched()
        {
            ScriptTaskTo(File);
            _rig.Http.AnswerRedirect("GET", File, 302, "http://cdn.example/m.fbx");

            var job = Generate();

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual("refusing to follow a download redirect to a non-https URL", job.Error);
            Assert.IsEmpty(_rig.Http.AuthorizationsTo("cdn.example"));
        }

        [Test]
        public void EndlessRedirectsStopAfterTheHopLimit()
        {
            ScriptTaskTo(File);
            _rig.Http.AnswerRedirect("GET", File, 302, File);

            var job = Generate();

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual($"Download failed (more than {GenJobRunner.MaxRedirects} redirects).", job.Error);
            Assert.AreEqual(GenJobRunner.MaxRedirects + 1, _rig.Http.Requests.Count(r => r.Url == File));
        }

        [Test]
        public void TheDefaultDownloadCapIs512Mb()
        {
            Assert.AreEqual(512L * 1024 * 1024, GenJobRunner.DefaultMaxDownloadBytes);
        }

        [Test]
        public void ADownloadOverTheCapFailsAndTheTransportIsToldTheCap()
        {
            _rig.Http.Answer("POST", MeshyProvider.TextEndpoint, 202, "{\"result\":\"0193abc\"}")
                .Answer("GET", Task, 200, "{\"status\":\"SUCCEEDED\",\"output\":{\"model_urls\":{\"fbx\":\"" + File + "\"}}}")
                .AnswerBytes("GET", File, 200, new byte[] { 1, 2, 3, 4 });
            var job = _rig.Jobs.Start(GenProviders.Model, "meshy");
            var runner = new GenJobRunner(_rig.Jobs, new GenResultWriter(_rig.Backend, _rig.Now), _rig.Http,
                (span, token) => System.Threading.Tasks.Task.CompletedTask, _rig.Now) { MaxDownloadBytes = 3 };
            var request = new GenRequest { Family = GenProviders.Model, Provider = "meshy", Prompt = "crate", Format = "fbx",
                Name = "crate", OutputFolder = "Assets/Generated/Models" };

            runner.RunAsync(job, new MeshyProvider(_rig.Http), request, Key).Wait();

            Assert.AreEqual(GenJobState.Failed, job.State);
            Assert.AreEqual("Download failed (larger than 3 bytes).", job.Error);
            Assert.AreEqual(3, _rig.Http.Requests.Single(r => r.Url == File).MaxResponseBytes);
            Assert.IsFalse(System.IO.Directory.Exists(_rig.File("Assets/Generated/Models")) &&
                           System.IO.Directory.EnumerateFiles(_rig.File("Assets/Generated/Models")).Any(), "nothing was written");
        }
    }
}
