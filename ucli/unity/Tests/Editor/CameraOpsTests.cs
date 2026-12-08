using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// `cam create-camera|set-target|set-lens|set-priority|list-cameras|screenshot|screenshot-multiview` on a Built-in Camera.
    /// Cinemachine itself is only exercised by live goldens (it is an optional package); here the guard for a project
    /// without it is checked.
    /// </summary>
    public class CameraOpsTests : SceneTestBase
    {
        private GameObject _made;

        private static JObject P(string json) => JObject.Parse(json);

        private static JToken Data(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return result.Data;
        }

        private GameObject CameraObject(string name)
        {
            _made = new GameObject(name);
            _made.AddComponent<Camera>();
            return _made;
        }

        [TearDown]
        public void DestroyCamera()
        {
            if (_made != null) Object.DestroyImmediate(_made);
        }

        [Test]
        public void CreateMakesACameraWithTheGivenLensAndSaysCinemachineIsMissing()
        {
            Assume.That(CinemachineApi.Installed, Is.False, "Cinemachine is installed: the plain-camera path is not taken");

            var data = Data(CameraOps.Create(P("{\"name\":\"UcliTestCam\",\"fieldOfView\":42,\"nearClipPlane\":0.5,\"farClipPlane\":200}")));

            _made = (GameObject)ObjectIds.Resolve((int)data["instanceID"]);
            Assert.IsNotNull(_made);
            Assert.AreEqual("UcliTestCam", _made.name);
            var camera = _made.GetComponent<Camera>();
            Assert.AreEqual(42f, camera.fieldOfView);
            Assert.AreEqual(0.5f, camera.nearClipPlane);
            Assert.AreEqual(200f, camera.farClipPlane);
            Assert.IsFalse((bool)data["cinemachine"]);
            StringAssert.Contains("com.unity.cinemachine", (string)data["hint"]);
        }

        [Test]
        public void CreateReadsItsSettingsFromAPropertiesObjectToo()
        {
            Assume.That(CinemachineApi.Installed, Is.False);

            var data = Data(CameraOps.Create(P("{\"properties\":{\"name\":\"UcliTestCam2\",\"fieldOfView\":33}}")));

            _made = (GameObject)ObjectIds.Resolve((int)data["instanceID"]);
            Assert.AreEqual("UcliTestCam2", _made.name);
            Assert.AreEqual(33f, _made.GetComponent<Camera>().fieldOfView);
        }

        [Test]
        public void CreateWithAFollowTargetPlacesTheCameraBehindAndAboveIt()
        {
            Assume.That(CinemachineApi.Installed, Is.False);
            Root.transform.position = new Vector3(10, 0, 0);

            var data = Data(CameraOps.Create(P("{\"name\":\"UcliTestCam3\",\"follow\":\"UcliTestRoot\"}")));

            _made = (GameObject)ObjectIds.Resolve((int)data["instanceID"]);
            Assert.AreEqual(new Vector3(10, 5, -10), _made.transform.position);
        }

        [Test]
        public void SetLensChangesOnlyTheGivenSettings()
        {
            Assume.That(CinemachineApi.Installed, Is.False);
            var go = CameraObject("UcliTestCamLens");
            var camera = go.GetComponent<Camera>();
            var near = camera.nearClipPlane;

            var data = Data(CameraOps.SetLens(P("{\"target\":\"UcliTestCamLens\",\"fieldOfView\":75,\"farClipPlane\":500}")));

            Assert.AreEqual(75f, camera.fieldOfView);
            Assert.AreEqual(500f, camera.farClipPlane);
            Assert.AreEqual(near, camera.nearClipPlane);
            Assert.AreEqual(ObjectIds.Of(go), (int)data["instanceID"]);
        }

        [Test]
        public void SetPriorityWritesTheCameraDepth()
        {
            Assume.That(CinemachineApi.Installed, Is.False);
            var go = CameraObject("UcliTestCamPriority");

            var data = Data(CameraOps.SetPriority(P("{\"target\":\"UcliTestCamPriority\",\"priority\":5}")));

            Assert.AreEqual(5f, go.GetComponent<Camera>().depth);
            Assert.AreEqual(5f, (float)data["depth"]);
        }

        [Test]
        public void SetTargetTurnsTheCameraTowardsTheObject()
        {
            Assume.That(CinemachineApi.Installed, Is.False);
            var go = CameraObject("UcliTestCamTarget");
            go.transform.position = Vector3.zero;
            Root.transform.position = new Vector3(0, 0, 10);

            Data(CameraOps.SetTarget(P("{\"target\":\"UcliTestCamTarget\",\"lookAt\":\"UcliTestRoot\"}")));

            Assert.AreEqual(0f, Vector3.Angle(go.transform.forward, Vector3.forward), 0.01f);
        }

        [Test]
        public void SetTargetNeedsAFollowOrLookAtThatExists()
        {
            Assume.That(CinemachineApi.Installed, Is.False);
            CameraObject("UcliTestCamNoTarget");

            var none = CameraOps.SetTarget(P("{\"target\":\"UcliTestCamNoTarget\"}"));
            var ghost = CameraOps.SetTarget(P("{\"target\":\"UcliTestCamNoTarget\",\"follow\":\"Ghost\"}"));

            StringAssert.Contains("'follow' or 'lookAt'", none.Error);
            StringAssert.Contains("'Ghost' not found", ghost.Error);
        }

        [Test]
        public void CameraCommandsNameAMissingTargetOrCamera()
        {
            Assume.That(CinemachineApi.Installed, Is.False);

            StringAssert.Contains("Target Camera not found", CameraOps.SetLens(P("{\"target\":\"Ghost\"}")).Error);
            StringAssert.Contains("No Camera component on 'UcliTestRoot'", CameraOps.SetLens(P("{\"target\":\"UcliTestRoot\"}")).Error);
        }

        [Test]
        public void ListCamerasReportsUnityCamerasAndTheCinemachineState()
        {
            var go = CameraObject("UcliTestCamList");
            go.GetComponent<Camera>().depth = 3;

            var data = Data(CameraListing.List(new JObject()));

            var mine = data["unityCameras"].Single(c => (string)c["name"] == "UcliTestCamList");
            Assert.AreEqual(ObjectIds.Of(go), (int)mine["instanceID"]);
            Assert.AreEqual(3f, (float)mine["depth"]);
            Assert.AreEqual(go.GetComponent<Camera>().fieldOfView, (float)mine["fieldOfView"]);
            Assert.IsFalse((bool)mine["hasBrain"]);
            Assert.AreEqual(CinemachineApi.Installed, (bool)data["cinemachineInstalled"]);
            Assert.IsInstanceOf<JArray>(data["cinemachineCameras"]);
            if (!CinemachineApi.Installed) Assert.AreEqual(JTokenType.Null, data["brain"].Type);
        }

        [Test]
        public void CinemachineOnlyCommandsSayTheyRequireThePackageWhenItIsMissing()
        {
            Assume.That(CinemachineApi.Installed, Is.False);
            var table = Ucli.Editor.Bridge.BridgeHost.BuildToolTable();

            foreach (var type in new[] { "ensure-brain", "get-brain-status", "set-body", "set-aim", "set-noise", "add-extension", "remove-extension", "set-blend", "force-camera", "release-override" })
            {
                Assert.IsTrue(table.TryGet("cam." + type, out var entry), type);
                var result = entry.Handler(new JObject());
                Assert.IsFalse(result.IsSuccess, type);
                StringAssert.Contains("requires the Cinemachine package (com.unity.cinemachine)", result.Error, type);
            }
        }

        [Test]
        public void GetBrainStatusNamesTheAction()
        {
            Assume.That(CinemachineApi.Installed, Is.False);

            var result = CinemachineBrains.Require("get_brain_status");

            Assert.AreEqual(
                "Action 'get_brain_status' requires the Cinemachine package (com.unity.cinemachine). No CinemachineBrain available. Cinemachine package not installed.",
                result.Error);
        }

        [Test]
        public void ScreenshotWithoutACameraSaysSo()
        {
            Assume.That(Camera.allCamerasCount, Is.EqualTo(0));

            var result = CameraShots.Screenshot(new JObject());

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("No camera found", result.Error);
        }

        [Test]
        public void MultiviewWithoutRenderersSaysSo()
        {
            Assume.That(Object.FindObjectsOfType<Renderer>().Length, Is.EqualTo(0));

            var result = CameraShots.Multiview(new JObject());

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("No renderers found", result.Error);
        }

        [Test]
        public void ComposeJoinsTilesIntoAGrid()
        {
            var tiles = Enumerable.Range(0, 6).Select(i =>
            {
                var tile = new Texture2D(4, 4, TextureFormat.RGB24, false);
                tile.SetPixels(Enumerable.Repeat(new Color(i / 10f, 0, 0), 16).ToArray());
                tile.Apply();
                return tile;
            }).ToList();
            try
            {
                var sheet = CameraShots.Compose(tiles, 4, 3);

                Assert.AreEqual(12, sheet.width);
                Assert.AreEqual(8, sheet.height);
                Object.DestroyImmediate(sheet);
            }
            finally
            {
                foreach (var tile in tiles) Object.DestroyImmediate(tile);
            }
        }
    }
}
