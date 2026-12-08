using System.Collections;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Ucli.Tests
{
    /// <summary>
    /// `gfx bake-start`, `bake-cancel`, `bake-clear` and the status poll of a started bake. A real bake is started and cancelled at
    /// once, in a scene saved inside the scratch folder (so any lighting data lands there and goes with it); the tests do not wait
    /// for a bake to finish. They are inconclusive when the Editor cannot start a bake (one is already running, or the scene
    /// has nothing to bake with).
    /// </summary>
    public class BakeLifecycleTests : TempAssetTestBase
    {
        private const double WaitSeconds = 60;

        private static JObject P(string json) => JObject.Parse(json);

        [SetUp]
        public void PrepareABakeableScratchScene()
        {
            Assume.That(Lightmapping.isRunning, Is.False, "a bake is already running");
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "UcliBakeCube";
            cube.transform.SetParent(Root.transform);
            GameObjectUtility.SetStaticEditorFlags(cube, StaticEditorFlags.ContributeGI);
            var light = new GameObject("UcliBakeLight").AddComponent<Light>();
            light.type = LightType.Directional;
            light.lightmapBakeType = LightmapBakeType.Baked;
            light.transform.SetParent(Root.transform);
            Assert.IsTrue(EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), TempFolder + "/UcliBake.unity"), "the scratch scene was not saved");
        }

        [TearDown]
        public void StopAnyBakeAndLeaveTheScratchScene()
        {
            if (Lightmapping.isRunning) Lightmapping.Cancel();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        private static IEnumerator WaitUntilIdle()
        {
            var until = EditorApplication.timeSinceStartup + WaitSeconds;
            while (Lightmapping.isRunning && EditorApplication.timeSinceStartup < until) yield return null;
            Assert.IsFalse(Lightmapping.isRunning, "the bake did not stop");
        }

        [UnityTest]
        public IEnumerator StartAnswersAPendingJobThatNamesTheStatusWireType()
        {
            var started = BakeOps.Start(new JObject());
            Assume.That(started.IsSuccess, Is.True, started.Error);

            Assert.IsTrue(started.IsPending);
            StringAssert.StartsWith("bake-", started.PendingJob.JobId);
            Assert.AreEqual(BakeOps.StatusWireType, started.PendingJob.PollType);
            Assert.AreEqual("async", (string)started.Data["mode"]);
            StringAssert.Contains("Light bake started", started.Message);
            Assert.IsTrue(Lightmapping.isRunning);

            BakeOps.Cancel(new JObject());
            yield return WaitUntilIdle();
        }

        [UnityTest]
        public IEnumerator ThePollOfARunningBakeIsPendingAndOfACancelledOneFinished()
        {
            var started = BakeOps.Start(new JObject());
            Assume.That(started.IsSuccess, Is.True, started.Error);
            var jobId = started.PendingJob.JobId;

            var running = BakeOps.Status(P("{\"job_id\":\"" + jobId + "\"}"));
            Assert.IsTrue(running.IsSuccess, running.Error);
            Assert.IsTrue(running.IsPending);
            Assert.IsTrue((bool)running.Data["isRunning"]);

            BakeOps.Cancel(new JObject());
            yield return WaitUntilIdle();

            var finished = BakeOps.Status(P("{\"job_id\":\"" + jobId + "\"}"));
            Assert.IsTrue(finished.IsSuccess, finished.Error);
            Assert.IsFalse(finished.IsPending);
            Assert.AreEqual("Light bake finished.", finished.Message);
            Assert.IsFalse(BakeOps.Status(P("{\"job_id\":\"" + jobId + "\"}")).IsSuccess, "the job id is forgotten once it has finished");
        }

        [UnityTest]
        public IEnumerator CancelStopsARunningBakeAndAnswersItsMessage()
        {
            Assume.That(BakeOps.Start(new JObject()).IsSuccess, Is.True);

            var cancelled = BakeOps.Cancel(new JObject());
            yield return WaitUntilIdle();

            Assert.IsTrue(cancelled.IsSuccess, cancelled.Error);
            Assert.AreEqual("Light bake cancelled.", cancelled.Message);
        }

        [Test]
        public void CancelWithNothingRunningStillSucceeds()
        {
            var result = BakeOps.Cancel(new JObject());

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("Light bake cancelled.", result.Message);
        }

        [Test]
        public void ClearRemovesTheBakedLightingAndSaysSo()
        {
            var result = BakeOps.Clear(new JObject());

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("Cleared all baked lighting data and lighting data asset.", result.Message);
            Assert.AreEqual(0, LightmapSettings.lightmaps.Length);
        }
    }
}
