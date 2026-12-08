using System.IO;
using System.Linq;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// The provider-free `gen` commands against fakes: listings (golden shapes of tests/live/goldens/*/gen), status and
    /// cancel, remove-background, import-file. No OS key store, no network, no project asset is touched.
    /// </summary>
    public class GenOpsTests
    {
        private const string FakeOpenRouterKey = "fake-openrouter-value-0042";

        private GenJobStore _jobs;
        private string _root;
        private FakeModelImportBackend _backend;

        [SetUp]
        public void SetUp()
        {
            _jobs = new GenJobStore();
            _root = Path.Combine(Path.GetTempPath(), "ucli-gen-tests-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _backend = new FakeModelImportBackend(_root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private GenOps Ops(params (string provider, string key)[] keys) =>
            new GenOps(() => new KeyStore(new FakeKeySource(keys)), () => _jobs, _backend);

        private static JObject P(string json) => JObject.Parse(json);

        // ---- listings (goldens) -------------------------------------------------------------

        [Test]
        public void ImageProvidersMatchTheGoldenShape()
        {
            var result = Ops(("openrouter", FakeOpenRouterKey)).Providers("image");

            Assert.IsTrue(result.IsSuccess);
            Assert.AreEqual("2 image provider(s).", result.Message);
            Assert.IsTrue(JToken.DeepEquals(JObject.Parse(
                "{\"providers\": [{\"id\": \"fal\", \"kind\": \"image\", \"configured\": false, \"capabilities\": [\"text\", \"image\"]}, " +
                "{\"id\": \"openrouter\", \"kind\": \"image\", \"configured\": true, \"capabilities\": [\"text\", \"image\"]}]}"), result.Data),
                result.Data.ToString());
        }

        [Test]
        public void AudioProvidersMatchTheGoldenShape()
        {
            var result = Ops().Providers("audio");

            Assert.AreEqual("1 audio provider(s).", result.Message);
            Assert.IsTrue(JToken.DeepEquals(JObject.Parse(
                "{\"providers\": [{\"id\": \"fal\", \"kind\": \"audio\", \"configured\": false, \"capabilities\": [\"text\", \"music\", \"sfx\"]}]}"), result.Data));
        }

        [Test]
        public void ModelProvidersMatchTheGoldenShape()
        {
            var result = Ops().Providers("model");

            Assert.IsTrue(JToken.DeepEquals(JObject.Parse(
                "{\"providers\": [{\"id\": \"tripo\", \"kind\": \"model\", \"configured\": false, \"capabilities\": [\"text\", \"image\"]}, " +
                "{\"id\": \"meshy\", \"kind\": \"model\", \"configured\": false, \"capabilities\": [\"text\", \"image\"]}]}"), result.Data));
        }

        [Test]
        public void ImportProvidersListTheMarketplace()
        {
            var result = Ops(("sketchfab", "fake-sketchfab-value-01")).Providers("import");

            Assert.AreEqual("1 provider(s).", result.Message);
            Assert.IsTrue(JToken.DeepEquals(JObject.Parse(
                "{\"providers\": [{\"id\": \"sketchfab\", \"kind\": \"marketplace\", \"configured\": true, \"capabilities\": [\"search\", \"import\"]}]}"), result.Data));
        }

        [Test]
        public void AListingNeverCarriesAKeyValue()
        {
            var result = Ops(("fal", "fake-fal-value-0123456789")).Providers("image");

            StringAssert.DoesNotContain("fake-fal-value", result.Data.ToString());
            StringAssert.DoesNotContain("fake-fal-value", result.Message);
        }

        // ---- status --------------------------------------------------------------------------

        [Test]
        public void StatusOfAnUnknownJobIsTheGoldenError()
        {
            var result = Ops().Status("image", P("{\"job_id\": \"ucli-golden-no-such-job\"}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("No job found with ID 'ucli-golden-no-such-job'.", result.Error);
            Assert.IsNull(result.Data);
        }

        [Test]
        public void StatusNeedsAJobId()
        {
            Assert.AreEqual("'job_id' is required for status.", Ops().Status("audio", new JObject()).Error);
        }

        [Test]
        public void StatusOfARunningJobIsPendingOnItsFamilysStatusType()
        {
            var job = _jobs.Start("audio", "fal");
            _jobs.Update(job, GenJobState.Running, 0.25f);

            var result = Ops().Status("audio", P($"{{\"job_id\": \"{job.JobId}\"}}"));

            Assert.IsTrue(result.IsPending);
            Assert.AreEqual("gen.audio-status", result.PendingJob.PollType);
            Assert.AreEqual(3.0, result.PendingJob.IntervalS);
            Assert.AreEqual("Audio running (25%).", result.Message);
            Assert.AreEqual(job.JobId, (string)result.Data["job_id"]);
            Assert.AreEqual("running", (string)result.Data["state"]);
            Assert.AreEqual(0.25f, (float)result.Data["progress"]);
        }

        [Test]
        public void ImageJobsArePolledEveryTwoSeconds()
        {
            var job = _jobs.Start("image", "fal");

            var result = Ops().Status("image", P($"{{\"job_id\": \"{job.JobId}\"}}"));

            Assert.AreEqual(2.0, result.PendingJob.IntervalS);
            Assert.AreEqual("Image queued (0%).", result.Message);
        }

        [Test]
        public void StatusOfADoneJobNamesItsAsset()
        {
            var job = _jobs.Start("model", "tripo");
            _jobs.Settle(job, GenJobState.Done, null, "Assets/Generated/Models/ship.glb", "abc");

            var result = Ops().Status("model", P($"{{\"job_id\": \"{job.JobId}\"}}"));

            Assert.AreEqual("3D model generated: Assets/Generated/Models/ship.glb", result.Message);
            Assert.AreEqual(new[] { "state", "asset_path", "asset_guid", "progress" }, ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual(1f, (float)result.Data["progress"]);
        }

        [Test]
        public void StatusOfAFailedJobIsAToolErrorWithStateFailed()
        {
            var job = _jobs.Start("image", "fal");
            _jobs.Settle(job, GenJobState.Failed, "fal submit failed (status=402): no credits");

            var result = Ops().Status("image", P($"{{\"job_id\": \"{job.JobId}\"}}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("fal submit failed (status=402): no credits", result.Error);
            Assert.AreEqual("failed", (string)result.Data["state"]);
        }

        [Test]
        public void ImportStatusUsesImportWording()
        {
            var job = _jobs.Start("marketplace", "sketchfab");
            _jobs.Settle(job, GenJobState.Canceled, null);

            var result = Ops().Status("import", P($"{{\"job_id\": \"{job.JobId}\"}}"));

            Assert.AreEqual("Import canceled.", result.Message);
            Assert.AreEqual("canceled", (string)result.Data["state"]);
        }

        // ---- cancel / remove-background ------------------------------------------------------

        [Test]
        public void CancelAnswersAsBefore()
        {
            var job = _jobs.Start("image", "fal");

            Assert.AreEqual($"Cancel requested for job '{job.JobId}'.", Ops().Cancel(P($"{{\"job_id\": \"{job.JobId}\"}}")).Message);
            Assert.AreEqual("No cancelable job found with ID 'nope'.", Ops().Cancel(P("{\"job_id\": \"nope\"}")).Error);
            Assert.AreEqual("'job_id' is required for cancel.", Ops().Cancel(new JObject()).Error);
        }

        [Test]
        public void RemoveBackgroundIsNotImplemented()
        {
            var result = Ops().RemoveBackground(P("{\"imagePath\": \"Assets/a.png\"}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("remove_background is not implemented in this version.", result.Error);
        }

        // ---- import-file -----------------------------------------------------------------------

        private string WriteSource(string fileName, string contents = "o cube\nv 0 0 0\n")
        {
            var path = Path.Combine(_root, "outside", fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, contents);
            return path.Replace('\\', '/');
        }

        [Test]
        public void ImportFileCopiesIntoTheDefaultFolderAndImports()
        {
            var source = WriteSource("Crate Model.obj");

            var result = Ops().ImportFile(P($"{{\"sourcePath\": \"{source}\", \"animationType\": \"generic\", \"targetSize\": 2}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("Assets/Generated/Imported/Crate_Model.obj", (string)result.Data["asset_path"]);
            Assert.AreEqual("Imported model: Assets/Generated/Imported/Crate_Model.obj", result.Message);
            Assert.AreEqual(new[] { "asset_path", "asset_guid" }, ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            Assert.IsTrue(File.Exists(_backend.ToAbsolute("Assets/Generated/Imported/Crate_Model.obj")));
            Assert.AreEqual(("Assets/Generated/Imported/Crate_Model.obj", "generic", 2f), _backend.Settings.Single());
        }

        [Test]
        public void ImportFileNeverOverwritesAndHonoursNameAndFolder()
        {
            var source = WriteSource("a.fbx");
            var ops = Ops();
            var parameters = P($"{{\"sourcePath\": \"{source}\", \"name\": \"Ship\", \"outputFolder\": \"Assets/Art/Ships\"}}");

            var first = ops.ImportFile(parameters);
            var second = ops.ImportFile(parameters);

            Assert.AreEqual("Assets/Art/Ships/Ship.fbx", (string)first.Data["asset_path"]);
            Assert.AreEqual("Assets/Art/Ships/Ship_1.fbx", (string)second.Data["asset_path"]);
            Assert.AreEqual(1f, _backend.Settings[0].targetSize, "target size defaults to 1");
        }

        [Test]
        public void ImportFileErrorsNameTheProblem()
        {
            var ops = Ops();
            Assert.AreEqual("'source_path' is required.", ops.ImportFile(new JObject()).Error);
            Assert.AreEqual("Source file not found: D:/no/such.fbx", ops.ImportFile(P("{\"sourcePath\": \"D:/no/such.fbx\"}")).Error);
            var text = WriteSource("notes.txt");
            Assert.AreEqual("Unsupported model extension '.txt'. Supported: .fbx, .obj, .glb, .gltf, .zip.",
                ops.ImportFile(P($"{{\"sourcePath\": \"{text}\"}}")).Error);
            var model = WriteSource("m.obj");
            Assert.AreEqual("'output_folder' must resolve under the project's Assets folder.",
                ops.ImportFile(P($"{{\"sourcePath\": \"{model}\", \"outputFolder\": \"Packages/x\"}}")).Error);
            Assert.AreEqual("'output_folder' must resolve under the project's Assets folder.",
                ops.ImportFile(P($"{{\"sourcePath\": \"{model}\", \"outputFolder\": \"Assets/../ProjectSettings\"}}")).Error);
        }

        [Test]
        public void ImportFileOfGltfWithoutGltfastWritesNothing()
        {
            var source = WriteSource("m.glb");

            var result = Ops().ImportFile(P($"{{\"sourcePath\": \"{source}\"}}"));

            Assert.AreEqual(GenModelImporter.GltfastMissing, result.Error);
            Assert.IsFalse(Directory.Exists(_backend.ToAbsolute("Assets/Generated/Imported")));
        }

        [Test]
        public void ImportFileReportsAnAssetUnityDidNotRegister()
        {
            _backend.Unregistered = true;
            var source = WriteSource("m.obj");

            var result = Ops().ImportFile(P($"{{\"sourcePath\": \"{source}\"}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("did not import", result.Error);
        }
    }
}
