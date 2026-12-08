using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ucli.Tests
{
    /// <summary>`gfx bake-*` without a real bake (one takes minutes): probes, lighting settings and the bake job's status.</summary>
    public class BakeOpsTests : SceneTestBase
    {
        private static JObject P(string json) => JObject.Parse(json);

        private static JObject Data(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (JObject)result.Data;
        }

        private static string[] Keys(JObject data) => data.Properties().Select(p => p.Name).ToArray();

        private GameObject Created(JObject data)
        {
            var go = ObjectIds.Resolve((int)data["instanceID"]) as GameObject;
            Assert.IsNotNull(go);
            go.transform.SetParent(Root.transform); // removed with the test hierarchy
            return go;
        }

        [Test]
        public void TheProbeGridIsCenteredOnTheGroup()
        {
            var positions = ProbeGrid.Positions(3, 2, 3, 2f);

            Assert.AreEqual(18, positions.Length);
            Assert.AreEqual(new Vector3(-2f, -1f, -2f), positions[0]);
            Assert.AreEqual(new Vector3(2f, 1f, 2f), positions[17]);
            Assert.AreEqual(Vector3.zero, positions.Aggregate(Vector3.zero, (sum, p) => sum + p));
        }

        [Test]
        public void CreateLightProbeGroupMakesAGroupWithAGridOfProbes()
        {
            var data = Data(BakeOps.CreateLightProbeGroup(P("{\"name\":\"Probes\",\"spacing\":2}")));

            var go = Created(data);
            Assert.AreEqual("Probes", go.name);
            Assert.AreEqual(18, go.GetComponent<LightProbeGroup>().probePositions.Length);
            CollectionAssert.AreEqual(new[] { "instanceID", "probeCount", "gridSize", "spacing", "position" }, Keys(data));
            Assert.AreEqual("[3,2,3]", data["gridSize"].ToString(Newtonsoft.Json.Formatting.None));
            Assert.AreEqual("2.0", data["spacing"].ToString(Newtonsoft.Json.Formatting.None));
        }

        [Test]
        public void CreateLightProbeGroupTakesAGridSizeAndPosition()
        {
            var data = Data(BakeOps.CreateLightProbeGroup(P("{\"grid_size\":[2,2,2],\"position\":[1,2,3]}")));

            var go = Created(data);
            Assert.AreEqual("Light Probes", go.name);
            Assert.AreEqual(new Vector3(1, 2, 3), go.transform.position);
            Assert.AreEqual(8, (int)data["probeCount"]);
        }

        [Test]
        public void SetProbePositionsReplacesTheProbes()
        {
            var group = Root.AddComponent<LightProbeGroup>();

            var data = Data(BakeOps.SetProbePositions(P("{\"target\":\"UcliTestRoot\",\"positions\":[[0,0,0],[1,0,0]]}")));

            Assert.AreEqual(2, group.probePositions.Length);
            Assert.AreEqual(new Vector3(1, 0, 0), group.probePositions[1]);
            CollectionAssert.AreEqual(new[] { "instanceID", "probeCount" }, Keys(data));
        }

        [Test]
        public void SetProbePositionsNeedsAGroupAndPositions()
        {
            var noGroup = BakeOps.SetProbePositions(P("{\"target\":\"UcliTestRoot\",\"positions\":[[0,0,0]]}"));
            Root.AddComponent<LightProbeGroup>();
            var noPositions = BakeOps.SetProbePositions(P("{\"target\":\"UcliTestRoot\"}"));
            var badPosition = BakeOps.SetProbePositions(P("{\"target\":\"UcliTestRoot\",\"positions\":[[0,0]]}"));
            var noTarget = BakeOps.SetProbePositions(P("{\"target\":\"NoSuchProbes\",\"positions\":[[0,0,0]]}"));

            StringAssert.Contains("LightProbeGroup", noGroup.Error);
            StringAssert.Contains("'positions'", noPositions.Error);
            StringAssert.Contains("index 0", badPosition.Error);
            StringAssert.Contains("NoSuchProbes", noTarget.Error);
        }

        [Test]
        public void CreateReflectionProbeSetsItsModeAndResolution()
        {
            var data = Data(BakeOps.CreateReflectionProbe(P("{\"name\":\"Refl\",\"resolution\":16,\"mode\":\"realtime\"}")));

            var probe = Created(data).GetComponent<ReflectionProbe>();
            Assert.AreEqual(16, probe.resolution);
            Assert.AreEqual(ReflectionProbeMode.Realtime, probe.mode);
            CollectionAssert.AreEqual(new[] { "instanceID", "mode", "resolution", "hdr", "boxProjection", "size", "position" }, Keys(data));
            Assert.AreEqual("Realtime", (string)data["mode"]);
        }

        [Test]
        public void CreateReflectionProbeRefusesAnUnknownModeAndCreatesNothing()
        {
            var before = Object.FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None).Length;

            var result = BakeOps.CreateReflectionProbe(P("{\"mode\":\"Sometimes\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Sometimes", result.Error);
            Assert.AreEqual(before, Object.FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None).Length);
        }

        [Test]
        public void BakeReflectionProbeNamesATargetWithoutAProbe()
        {
            var result = BakeOps.BakeReflectionProbe(P("{\"target\":\"UcliTestRoot\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("ReflectionProbe", result.Error);
        }

        [Test]
        public void StatusReportsTheBakeState()
        {
            var data = Data(BakeOps.Status(new JObject()));

            CollectionAssert.AreEqual(new[] { "isRunning", "bakedGI", "realtimeGI", "lightmapCount" }, Keys(data));
            Assert.AreEqual(Lightmapping.isRunning, (bool)data["isRunning"]);
        }

        [Test]
        public void StatusOfAJobThatWasNeverStartedFails()
        {
            var result = BakeOps.Status(P("{\"job_id\":\"bake-not-a-job\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("bake-not-a-job", result.Error);
        }

        [Test]
        public void GetSettingsReportsTheLightingSettings()
        {
            var data = Data(BakeOps.GetSettings(new JObject()));

            CollectionAssert.IsSubsetOf(
                new[] { "name", "path", "bakedGI", "realtimeGI", "lightmapper", "lightmapResolution", "lightmapMaxSize", "directSampleCount",
                    "indirectSampleCount", "environmentSampleCount", "mixedBakeMode", "lightmapCompression", "ao", "aoMaxDistance" },
                Keys(data));
            Assert.IsTrue(Keys(data).Contains("maxBounces") || Keys(data).Contains("bounceCount"));
        }

        [Test]
        public void SetSettingsChangesKnownSettingsAndListsUnknownOnes()
        {
            Data(BakeOps.GetSettings(new JObject())); // makes sure the scene has lighting settings
            var before = Lightmapping.lightingSettings.lightmapResolution;
            try
            {
                var data = Data(BakeOps.SetSettings(P("{\"settings\":{\"lightmap_resolution\":12,\"noSuchSetting\":1}}")));

                Assert.AreEqual(12f, Lightmapping.lightingSettings.lightmapResolution);
                CollectionAssert.AreEqual(new[] { "lightmap_resolution" }, data["changed"].Select(t => (string)t).ToArray());
                CollectionAssert.AreEqual(new[] { "noSuchSetting" }, data["failed"].Select(t => (string)t).ToArray());
            }
            finally
            {
                Lightmapping.lightingSettings.lightmapResolution = before;
            }
        }

        [Test]
        public void SetSettingsWithOnlyUnknownSettingsFails()
        {
            var result = BakeOps.SetSettings(P("{\"settings\":{\"noSuchSetting\":1}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("noSuchSetting", result.Error);
        }

        [Test]
        public void SetSettingsNeedsSettings()
        {
            var result = BakeOps.SetSettings(new JObject());

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("'settings'", result.Error);
        }
    }
}
