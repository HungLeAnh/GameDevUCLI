using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// The Cinemachine commands (`cam.create-camera`, `set-*`, `*-extension`, `ensure-brain`, `get-brain-status`, `force-camera`,
    /// `release-override`, `list-cameras`) against the real package. The package is not installed in every consumer project, so
    /// each test is gated with Assume (inconclusive, never a pass) and runs where it is (DailyCooking, Cinemachine 3). Type and
    /// field names follow the Cinemachine 3 sources: CinemachineCamera (Priority, Lens, Follow, LookAt, GetCinemachineComponent),
    /// CinemachineBrain (DefaultBlend.Style/Time, SetCameraOverride, ReleaseCameraOverride), CinemachineCameraOffset (an extension).
    /// </summary>
    public class CinemachineOpsTests : SceneTestBase
    {
        private const string CameraName = "UcliCmCamera";
        private const string TargetName = "UcliCmTarget";
        private const string HostName = "UcliCmHost";

        private BridgeToolTable _table;

        private static string Cam => $"\"target\":\"{CameraName}\",\"searchMethod\":\"by_name\"";

        [SetUp]
        public void RequireCinemachine3()
        {
            Assume.That(CinemachineApi.Installed, Is.True, "Cinemachine is not installed in this project");
            Assume.That(CinemachineApi.IsVersion3, Is.True, "these tests follow the Cinemachine 3 API");
            _table = new BridgeToolTable();
            CameraTools.Register(_table);
            new GameObject(TargetName);
        }

        [TearDown]
        public void RemoveWhatTheTestMade()
        {
            if (_table != null) Call("cam.release-override");
            foreach (var go in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().Where(go => go.name.StartsWith("UcliCm"))) Object.DestroyImmediate(go);
        }

        private UcliToolResult Call(string wire, string json = "{}") =>
            _table.Entries.First(entry => entry.WireType == wire).Handler(JObject.Parse(json));

        private UcliToolResult Create(string json = "{}")
        {
            var result = Call("cam.create-camera", json);
            Assert.IsTrue(result.IsSuccess, result.Error);
            return result;
        }

        private static Component CmCamera() => GameObject.Find(CameraName).GetComponent(CinemachineApi.CameraType);

        private static float LensField(string name)
        {
            using (var serialized = new SerializedObject(CmCamera())) return serialized.FindProperty("Lens").FindPropertyRelative(name).floatValue;
        }

        // ---- cameras ----

        [Test]
        public void CreateBuildsACinemachineCameraWithTheFollowPresetsBodyAndAim()
        {
            var result = Create($"{{\"name\":\"{CameraName}\",\"priority\":25,\"follow\":\"{TargetName}\",\"lookAt\":\"{TargetName}\"}}");

            Assert.IsTrue((bool)result.Data["cinemachine"]);
            Assert.AreEqual("follow", (string)result.Data["preset"]);
            Assert.AreEqual("CinemachineFollow", (string)result.Data["body"]);
            Assert.AreEqual("CinemachineRotationComposer", (string)result.Data["aim"]);
            var camera = CmCamera();
            Assert.IsNotNull(camera);
            Assert.AreEqual(25, CinemachineApi.ReadPriority(camera));
            Assert.AreEqual(TargetName, ((Transform)CinemachineApi.Get(camera, "Follow")).name);
            Assert.AreEqual(TargetName, ((Transform)CinemachineApi.Get(camera, "LookAt")).name);
            Assert.AreEqual("CinemachineFollow", CinemachineApi.PipelineComponent(camera, "Body").GetType().Name);
        }

        [Test]
        public void CreateWithAnUnknownPresetListsTheValidOnes()
        {
            var result = Call("cam.create-camera", "{\"preset\":\"nonsense\"}");

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Unknown preset 'nonsense'", result.Error);
            StringAssert.Contains("third_person", result.Error);
        }

        [Test]
        public void SetPriorityAndSetLensWriteTheCamerasFields()
        {
            Create($"{{\"name\":\"{CameraName}\"}}");

            var priority = Call("cam.set-priority", $"{{{Cam},\"priority\":42}}");
            var lens = Call("cam.set-lens", $"{{{Cam},\"fieldOfView\":33,\"nearClipPlane\":0.7,\"farClipPlane\":321}}");

            Assert.IsTrue(priority.IsSuccess, priority.Error);
            Assert.AreEqual(42, (int)priority.Data["priority"]);
            Assert.AreEqual(42, CinemachineApi.ReadPriority(CmCamera()));
            Assert.IsTrue(lens.IsSuccess, lens.Error);
            Assert.AreEqual(33f, LensField("FieldOfView"), 1e-4f);
            Assert.AreEqual(0.7f, LensField("NearClipPlane"), 1e-4f);
            Assert.AreEqual(321f, LensField("FarClipPlane"), 1e-3f);
        }

        [Test]
        public void SetTargetPointsTheCameraAtTheNamedObjectAndNullClearsIt()
        {
            Create($"{{\"name\":\"{CameraName}\"}}");

            var set = Call("cam.set-target", $"{{{Cam},\"follow\":\"{TargetName}\",\"lookAt\":\"{TargetName}\"}}");
            Assert.IsTrue(set.IsSuccess, set.Error);
            Assert.AreEqual(TargetName, ((Transform)CinemachineApi.Get(CmCamera(), "Follow")).name);
            Assert.AreEqual(TargetName, ((Transform)CinemachineApi.Get(CmCamera(), "LookAt")).name);

            var cleared = Call("cam.set-target", $"{{{Cam},\"properties\":{{\"follow\":null}}}}");
            Assert.IsTrue(cleared.IsSuccess, cleared.Error);
            Assert.IsNull(CinemachineApi.Get(CmCamera(), "Follow"));
        }

        [Test]
        public void CameraCommandsOnAGameObjectWithoutACinemachineCameraSaySo()
        {
            new GameObject(CameraName);

            foreach (var wire in new[] { "cam.set-target", "cam.set-lens", "cam.set-priority", "cam.set-body", "cam.set-aim", "cam.set-noise" })
            {
                var result = Call(wire, $"{{{Cam}}}");

                Assert.IsFalse(result.IsSuccess, wire);
                Assert.AreEqual("Target CinemachineCamera not found.", result.Error, wire);
            }
        }

        // ---- pipeline stages and extensions ----

        [Test]
        public void SetBodySwapsTheBodyComponentAndSetAimNeedsAnAimTypeWhenThereIsNone()
        {
            Create($"{{\"name\":\"{CameraName}\",\"preset\":\"top_down\"}}");

            var swapped = Call("cam.set-body", $"{{{Cam},\"bodyType\":\"CinemachineThirdPersonFollow\"}}");
            var noAim = Call("cam.set-aim", $"{{{Cam}}}");

            Assert.IsTrue(swapped.IsSuccess, swapped.Error);
            Assert.AreEqual("CinemachineThirdPersonFollow", (string)swapped.Data["body"]);
            Assert.AreEqual("CinemachineThirdPersonFollow", CinemachineApi.PipelineComponent(CmCamera(), "Body").GetType().Name);
            Assert.IsNull(GameObject.Find(CameraName).GetComponent(CinemachineApi.ResolveComponent("CinemachineFollow")), "the old body was not removed");
            Assert.IsFalse(noAim.IsSuccess);
            StringAssert.Contains("No Aim component", noAim.Error);
            StringAssert.Contains("aimType", noAim.Error);
        }

        [Test]
        public void SetBodyWithAnUnknownTypeSaysItCouldNotResolveIt()
        {
            Create($"{{\"name\":\"{CameraName}\"}}");

            var result = Call("cam.set-body", $"{{{Cam},\"bodyType\":\"NoSuchBody\"}}");

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Could not resolve body component type 'NoSuchBody'", result.Error);
        }

        [Test]
        public void SetNoiseAddsThePerlinComponentOnceThenConfiguresIt()
        {
            Create($"{{\"name\":\"{CameraName}\"}}");

            var added = Call("cam.set-noise", $"{{{Cam}}}");
            var configured = Call("cam.set-noise", $"{{{Cam},\"properties\":{{\"AmplitudeGain\":2.5}}}}");

            Assert.IsTrue(added.IsSuccess, added.Error);
            Assert.IsTrue((bool)added.Data["added"]);
            Assert.IsTrue(configured.IsSuccess, configured.Error);
            Assert.IsFalse((bool)configured.Data["added"]);
            var noise = CinemachineApi.PipelineComponent(CmCamera(), "Noise");
            Assert.AreEqual("CinemachineBasicMultiChannelPerlin", noise.GetType().Name);
            Assert.AreEqual(2.5f, (float)noise.GetType().GetField("AmplitudeGain", BindingFlags.Public | BindingFlags.Instance).GetValue(noise), 1e-5f);
        }

        [Test]
        public void ExtensionsAreAddedOnceAndRemovedOnce()
        {
            Create($"{{\"name\":\"{CameraName}\"}}");
            var type = CinemachineApi.ResolveComponent("CinemachineCameraOffset");
            Assert.IsNotNull(type);

            var added = Call("cam.add-extension", $"{{{Cam},\"extensionType\":\"CinemachineCameraOffset\"}}");
            var again = Call("cam.add-extension", $"{{{Cam},\"extensionType\":\"CinemachineCameraOffset\"}}");
            Assert.IsTrue(added.IsSuccess, added.Error);
            Assert.AreEqual("CinemachineCameraOffset", (string)added.Data["extensionType"]);
            Assert.IsNotNull(GameObject.Find(CameraName).GetComponent(type));
            StringAssert.Contains("already exists", again.Message);

            var removed = Call("cam.remove-extension", $"{{{Cam},\"extensionType\":\"CinemachineCameraOffset\"}}");
            var gone = Call("cam.remove-extension", $"{{{Cam},\"extensionType\":\"CinemachineCameraOffset\"}}");
            Assert.IsTrue(removed.IsSuccess, removed.Error);
            Assert.IsNull(GameObject.Find(CameraName).GetComponent(type));
            Assert.IsFalse(gone.IsSuccess);
            StringAssert.Contains("not found on", gone.Error);
        }

        [Test]
        public void AnExtensionCommandNeedsAnExtensionType()
        {
            Create($"{{\"name\":\"{CameraName}\"}}");

            var result = Call("cam.add-extension", $"{{{Cam}}}");

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("'extensionType' property is required.", result.Error);
        }

        // ---- the brain ----

        private void GivenACameraObject() => new GameObject(HostName).AddComponent<Camera>();

        [Test]
        public void EnsureBrainAddsOneToTheNamedCameraAndAnswersAlreadyExistedTheSecondTime()
        {
            Assume.That(CinemachineApi.FindBrain(), Is.Null, "the scene already has a CinemachineBrain");
            GivenACameraObject();

            var first = Call("cam.ensure-brain", $"{{\"camera\":\"{HostName}\"}}");
            var second = Call("cam.ensure-brain", $"{{\"camera\":\"{HostName}\"}}");

            Assert.IsTrue(first.IsSuccess, first.Error);
            Assert.IsFalse((bool)first.Data["alreadyExisted"]);
            Assert.IsNotNull(GameObject.Find(HostName).GetComponent(CinemachineApi.BrainType));
            Assert.IsTrue((bool)second.Data["alreadyExisted"]);
            Assert.AreEqual(1, CinemachineApi.FindAll(CinemachineApi.BrainType).Length);
        }

        [Test]
        public void GetBrainStatusWithoutABrainSaysSoAndWithOneReportsItsGameObject()
        {
            Assume.That(CinemachineApi.FindBrain(), Is.Null, "the scene already has a CinemachineBrain");
            var missing = Call("cam.get-brain-status");
            GivenACameraObject();
            Assert.IsTrue(Call("cam.ensure-brain", $"{{\"camera\":\"{HostName}\"}}").IsSuccess);

            var status = Call("cam.get-brain-status");

            Assert.IsFalse(missing.IsSuccess);
            Assert.AreEqual("No CinemachineBrain found in the scene.", missing.Error);
            Assert.IsTrue(status.IsSuccess, status.Error);
            Assert.AreEqual(HostName, (string)status.Data["gameObject"]);
            Assert.IsNotNull(status.Data["isBlending"]);
            Assert.IsNotNull(((JObject)status.Data).Property("activeCameraName"));
        }

        [Test]
        public void SetBlendWritesTheBrainsDefaultBlendStyleAndTime()
        {
            Assume.That(CinemachineApi.FindBrain(), Is.Null, "the scene already has a CinemachineBrain");
            GivenACameraObject();
            Assert.IsTrue(Call("cam.ensure-brain", $"{{\"camera\":\"{HostName}\"}}").IsSuccess);

            var result = Call("cam.set-blend", "{\"style\":\"Linear\",\"duration\":1.5}");

            Assert.IsTrue(result.IsSuccess, result.Error);
            using (var serialized = new SerializedObject(CinemachineApi.FindBrain()))
            {
                var blend = serialized.FindProperty("DefaultBlend");
                Assert.AreEqual("Linear", blend.FindPropertyRelative("Style").enumNames[blend.FindPropertyRelative("Style").enumValueIndex]);
                Assert.AreEqual(1.5f, blend.FindPropertyRelative("Time").floatValue, 1e-5f);
            }
        }

        [Test]
        public void SetBlendWithoutABrainTellsYouToEnsureOne()
        {
            Assume.That(CinemachineApi.FindBrain(), Is.Null, "the scene already has a CinemachineBrain");

            var result = Call("cam.set-blend", "{\"duration\":1}");

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("ensure_brain", result.Error);
        }

        [Test]
        public void ForceCameraThenReleaseOverrideEndsTheOverrideItMade()
        {
            Assume.That(CinemachineApi.FindBrain(), Is.Null, "the scene already has a CinemachineBrain");
            GivenACameraObject();
            Create($"{{\"name\":\"{CameraName}\"}}");
            Assert.IsTrue(Call("cam.ensure-brain", $"{{\"camera\":\"{HostName}\"}}").IsSuccess);

            var forced = Call("cam.force-camera", $"{{{Cam}}}");

            Assert.IsTrue(forced.IsSuccess, forced.Error);
            var method = (string)forced.Data["method"];
            Assert.That(method, Is.EqualTo("override").Or.EqualTo("priority"));
            var released = Call("cam.release-override");
            Assert.IsTrue(released.IsSuccess, released.Error);
            if (method == "override")
            {
                Assert.AreEqual((int)forced.Data["overrideId"], (int)released.Data["releasedOverrideId"]);
            }
            Assert.AreEqual("No active camera override to release.", Call("cam.release-override").Message);
        }

        [Test]
        public void ListCamerasReportsTheCinemachineCameraItsBodyAndAimAndTheBrain()
        {
            Assume.That(CinemachineApi.FindBrain(), Is.Null, "the scene already has a CinemachineBrain");
            GivenACameraObject();
            Create($"{{\"name\":\"{CameraName}\",\"priority\":7}}");
            Assert.IsTrue(Call("cam.ensure-brain", $"{{\"camera\":\"{HostName}\"}}").IsSuccess);

            var result = Call("cam.list-cameras");

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.IsTrue((bool)result.Data["cinemachineInstalled"]);
            Assert.AreNotEqual(JTokenType.Null, result.Data["brain"].Type);
            var listed = result.Data["cinemachineCameras"].First(c => (string)c["name"] == CameraName);
            Assert.AreEqual(7, (int)listed["priority"]);
            Assert.AreEqual("CinemachineFollow", (string)listed["body"]);
            Assert.AreEqual("CinemachineRotationComposer", (string)listed["aim"]);
            var unity = result.Data["unityCameras"].First(c => (string)c["name"] == HostName);
            Assert.IsTrue((bool)unity["hasBrain"]);
        }
    }
}
