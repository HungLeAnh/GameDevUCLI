using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`anim clip-create|get-info|add-curve|set-curve|set-vector-curve|create-preset|assign|add-event|remove-event`.</summary>
    public class ClipOpsTests : TempAssetTestBase
    {
        private static JObject P(string json) => JObject.Parse(json);

        private static JToken Data(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return result.Data;
        }

        private string Make(string name)
        {
            var path = $"{TempFolder}/{name}.anim";
            Data(ClipOps.Create(P($"{{\"clipPath\":\"{path}\"}}")));
            return path;
        }

        [Test]
        public void CreateWritesAClipWithTheGivenLengthRateAndLoop()
        {
            var path = $"{TempFolder}/Made.anim";

            var data = Data(ClipOps.Create(P($"{{\"clipPath\":\"{path}\",\"length\":2,\"frameRate\":30,\"loop\":true}}")));

            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            Assert.IsNotNull(clip);
            Assert.AreEqual(30f, clip.frameRate);
            Assert.IsTrue(AnimationUtility.GetAnimationClipSettings(clip).loopTime);
            Assert.AreEqual(path, (string)data["path"]);
            Assert.AreEqual("Made", (string)data["name"]);
            Assert.AreEqual(2f, (float)data["length"]);
            Assert.IsTrue((bool)data["isLooping"]);
        }

        [Test]
        public void CreateAddsTheExtensionAndRefusesToOverwrite()
        {
            var path = $"{TempFolder}/NoExt";

            Data(ClipOps.Create(P($"{{\"clipPath\":\"{path}\"}}")));
            var again = ClipOps.Create(P($"{{\"clipPath\":\"{path}.anim\"}}"));

            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<AnimationClip>(path + ".anim"));
            Assert.IsFalse(again.IsSuccess);
            StringAssert.Contains("already exists", again.Error);
        }

        [Test]
        public void CreateRequiresAPathAndRejectsOneOutsideTheProject()
        {
            var missing = ClipOps.Create(P("{}"));
            var outside = ClipOps.Create(P("{\"clipPath\":\"C:/Temp/x.anim\"}"));

            StringAssert.Contains("clipPath", missing.Error);
            Assert.IsFalse(outside.IsSuccess);
            Assert.AreEqual(AnimationAssets.InvalidPath, outside.Error);
            Assert.IsFalse(AssetDatabase.IsValidFolder("Assets/C_"), "a drive-letter path must not leave an Assets/C_ folder");
        }

        [Test]
        public void GetInfoListsCurvesAndEvents()
        {
            var path = Make("Info");
            Data(ClipOps.AddCurve(P($"{{\"clipPath\":\"{path}\",\"propertyPath\":\"localPosition.x\",\"keys\":[[0,0],[1,3]]}}")));
            Data(ClipOps.AddEvent(P($"{{\"clipPath\":\"{path}\",\"functionName\":\"Hit\",\"time\":0.5}}")));

            var info = Data(ClipOps.GetInfo(P($"{{\"clipPath\":\"{path}\"}}")));

            Assert.AreEqual(1, (int)info["curveCount"]);
            Assert.AreEqual("localPosition.x", (string)info["curves"][0]["propertyName"]);
            Assert.AreEqual("Transform", (string)info["curves"][0]["type"]);
            Assert.AreEqual(2, (int)info["curves"][0]["keyCount"]);
            Assert.AreEqual(1, (int)info["eventCount"]);
            Assert.AreEqual("Hit", (string)info["events"][0]["functionName"]);
        }

        [Test]
        public void GetInfoNamesAClipThatIsMissing()
        {
            var result = ClipOps.GetInfo(P($"{{\"clipPath\":\"{TempFolder}/None.anim\"}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("AnimationClip not found", result.Error);
        }

        [Test]
        public void AddCurveAppendsKeysAndSetCurveReplacesThem()
        {
            var path = Make("Curves");
            var binding = EditorCurveBinding.FloatCurve("", typeof(Transform), "localPosition.y");

            Data(ClipOps.AddCurve(P($"{{\"clipPath\":\"{path}\",\"propertyPath\":\"localPosition.y\",\"keys\":[[0,0],[1,1]]}}")));
            var added = Data(ClipOps.AddCurve(P($"{{\"clipPath\":\"{path}\",\"propertyPath\":\"localPosition.y\",\"keys\":[{{\"time\":2,\"value\":5}}]}}")));
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            Assert.AreEqual(3, (int)added["keyframeCount"]);
            Assert.AreEqual(3, AnimationUtility.GetEditorCurve(clip, binding).length);

            var replaced = Data(ClipOps.SetCurve(P($"{{\"clipPath\":\"{path}\",\"propertyPath\":\"localPosition.y\",\"keys\":[[0,9]]}}")));
            Assert.AreEqual(1, (int)replaced["keyframeCount"]);
            Assert.AreEqual(1, AnimationUtility.GetEditorCurve(clip, binding).length);
        }

        [Test]
        public void AddCurveAcceptsKeysGivenAsJsonText()
        {
            var path = Make("Text");

            var data = Data(ClipOps.AddCurve(new JObject
            {
                ["clipPath"] = path,
                ["propertyPath"] = "localScale.x",
                ["keys"] = "[[0,1],[1,2]]",
            }));

            Assert.AreEqual(2, (int)data["keyframeCount"]);
        }

        [Test]
        public void AddCurveNeedsKeysAndAKnownType()
        {
            var path = Make("Bad");

            var noKeys = ClipOps.AddCurve(P($"{{\"clipPath\":\"{path}\",\"propertyPath\":\"localPosition.x\"}}"));
            var badKeys = ClipOps.AddCurve(P($"{{\"clipPath\":\"{path}\",\"propertyPath\":\"localPosition.x\",\"keys\":[\"nope\"]}}"));
            var badType = ClipOps.AddCurve(P($"{{\"clipPath\":\"{path}\",\"propertyPath\":\"x\",\"type\":\"NoSuchComponent\",\"keys\":[[0,0]]}}"));

            StringAssert.Contains("'keys' is required", noKeys.Error);
            StringAssert.Contains("Failed to parse keyframes", badKeys.Error);
            StringAssert.Contains("Could not resolve type 'NoSuchComponent'", badType.Error);
        }

        [Test]
        public void SetVectorCurveWritesOneCurvePerAxis()
        {
            var path = Make("Vector");

            var data = Data(ClipOps.SetVectorCurve(P($"{{\"clipPath\":\"{path}\",\"property\":\"localscale\",\"keys\":[{{\"time\":0,\"value\":[1,1,1]}},{{\"time\":1,\"value\":[2,3,4]}}]}}")));

            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            CollectionAssert.AreEqual(new[] { "localScale.x", "localScale.y", "localScale.z" }, data["curves"].Select(c => (string)c).ToArray());
            Assert.AreEqual(3, AnimationUtility.GetCurveBindings(clip).Length);
            Assert.AreEqual(4f, AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Transform), "localScale.z")).keys[1].value);
            Assert.AreEqual(2, (int)data["keyframeCount"]);
        }

        [Test]
        public void SetVectorCurveRejectsAShortVector()
        {
            var path = Make("Short");

            var result = ClipOps.SetVectorCurve(P($"{{\"clipPath\":\"{path}\",\"property\":\"localPosition\",\"keys\":[{{\"time\":0,\"value\":[1,2]}}]}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("3-element array", result.Error);
        }

        [Test]
        public void AddAndRemoveEventsChangeTheClip()
        {
            var path = Make("Events");
            Data(ClipOps.AddEvent(P($"{{\"clipPath\":\"{path}\",\"functionName\":\"A\",\"time\":0.1}}")));
            var second = Data(ClipOps.AddEvent(P($"{{\"clipPath\":\"{path}\",\"functionName\":\"B\",\"time\":0.2,\"stringParameter\":\"s\",\"floatParameter\":1.5,\"intParameter\":7}}")));
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);

            Assert.AreEqual("s", (string)second["stringParameter"]);
            Assert.AreEqual(7, (int)second["intParameter"]);
            Assert.AreEqual(2, AnimationUtility.GetAnimationEvents(clip).Length);

            var byName = Data(ClipOps.RemoveEvent(P($"{{\"clipPath\":\"{path}\",\"functionName\":\"A\"}}")));
            Assert.AreEqual(1, (int)byName["removedCount"]);
            Assert.AreEqual(1, (int)byName["remainingCount"]);

            var byIndex = Data(ClipOps.RemoveEvent(P($"{{\"clipPath\":\"{path}\",\"eventIndex\":0}}")));
            Assert.AreEqual(0, (int)byIndex["remainingCount"]);
            Assert.AreEqual(0, AnimationUtility.GetAnimationEvents(clip).Length);
        }

        [Test]
        public void RemoveEventFailsWhenNothingMatchesOrTheIndexIsOutOfRange()
        {
            var path = Make("NoEvents");

            var none = ClipOps.RemoveEvent(P($"{{\"clipPath\":\"{path}\",\"functionName\":\"Nope\"}}"));
            var range = ClipOps.RemoveEvent(P($"{{\"clipPath\":\"{path}\",\"eventIndex\":3}}"));
            var neither = ClipOps.RemoveEvent(P($"{{\"clipPath\":\"{path}\"}}"));

            StringAssert.Contains("No matching events", none.Error);
            StringAssert.Contains("out of range", range.Error);
            StringAssert.Contains("eventIndex", neither.Error);
        }

        [Test]
        public void AddEventRequiresAFunctionName()
        {
            var path = Make("NoFunction");

            StringAssert.Contains("functionName", ClipOps.AddEvent(P($"{{\"clipPath\":\"{path}\"}}")).Error);
        }

        [Test]
        public void PresetWritesCurvesAndTakesItsOffsetFromTheTarget()
        {
            var path = $"{TempFolder}/Bounce.anim";
            Root.transform.localPosition = new Vector3(0, 4, 0);

            var data = Data(ClipPresets.Create(P($"{{\"clipPath\":\"{path}\",\"preset\":\"Bounce\",\"duration\":2,\"amplitude\":3,\"target\":\"UcliTestRoot\"}}")));

            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            var curve = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Transform), "localPosition.y"));
            Assert.AreEqual("bounce", (string)data["preset"]);
            Assert.AreEqual(1, (int)data["curveCount"]);
            Assert.AreEqual(4f, (float)data["offset"]["y"]);
            Assert.AreEqual(4f, curve.keys[0].value);
            Assert.AreEqual(7f, curve.keys[1].value, 0.001f);
            Assert.IsTrue((bool)data["isLooping"]);
        }

        [TestCase("pulse", 3)]
        [TestCase("fade", 1)]
        [TestCase("shake", 2)]
        [TestCase("slide_in", 1)]
        [TestCase("blink", 3)]
        public void EachPresetWritesItsCurves(string preset, int curves)
        {
            var path = $"{TempFolder}/{preset}.anim";

            var data = Data(ClipPresets.Create(P($"{{\"clipPath\":\"{path}\",\"preset\":\"{preset}\"}}")));

            Assert.AreEqual(curves, (int)data["curveCount"]);
        }

        [TestCase("rotate", "y")]
        [TestCase("spin", "z")]
        public void ARotationPresetCountsWhatTheEditorKeepsOfItsLoneEulerCurve(string preset, string axis)
        {
            // Like MCP, the preset writes one `localEulerAngles.<axis>` curve; whether the Editor keeps a lone Euler
            // component as a binding depends on the Unity version (2022.3 keeps none), so the count is compared with a
            // clip given the same curve directly.
            var reference = new AnimationClip();
            AnimationUtility.SetEditorCurve(reference, EditorCurveBinding.FloatCurve("", typeof(Transform), "localEulerAngles." + axis), AnimationCurve.Linear(0, 0, 1, 360));
            var expected = AnimationUtility.GetCurveBindings(reference).Length;
            UnityEngine.Object.DestroyImmediate(reference);

            var data = Data(ClipPresets.Create(P($"{{\"clipPath\":\"{TempFolder}/{preset}.anim\",\"preset\":\"{preset}\"}}")));

            Assert.AreEqual(expected, (int)data["curveCount"]);
        }

        [Test]
        public void PresetListsTheValidNamesWhenUnknownAndHonoursAnExplicitOffset()
        {
            var unknown = ClipPresets.Create(P($"{{\"clipPath\":\"{TempFolder}/U.anim\",\"preset\":\"wobble\"}}"));
            var offset = Data(ClipPresets.Create(P($"{{\"clipPath\":\"{TempFolder}/O.anim\",\"preset\":\"hover\",\"offset\":[1,2,3]}}")));

            StringAssert.Contains("Unknown preset 'wobble'", unknown.Error);
            StringAssert.Contains("bounce", unknown.Error);
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<AnimationClip>($"{TempFolder}/U.anim"));
            Assert.AreEqual(2f, (float)offset["offset"]["y"]);
        }

        [Test]
        public void AssignAddsALegacyAnimationToAnObjectWithNoAnimator()
        {
            var path = Make("Legacy");

            var result = ClipOps.Assign(P($"{{\"target\":\"UcliTestRoot\",\"clipPath\":\"{path}\"}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            StringAssert.Contains("Added Animation component", result.Message);
            Assert.IsNotNull(Root.GetComponent<Animation>());
            Assert.IsTrue(AssetDatabase.LoadAssetAtPath<AnimationClip>(path).legacy);
        }

        [Test]
        public void AssignOnAnAnimatorOnlyPointsAtTheClip()
        {
            var path = Make("Mecanim");
            Root.AddComponent<Animator>();

            var result = ClipOps.Assign(P($"{{\"target\":\"UcliTestRoot\",\"clipPath\":\"{path}\"}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            StringAssert.Contains("has an Animator component", result.Message);
            Assert.IsNull(Root.GetComponent<Animation>());
            Assert.IsFalse(AssetDatabase.LoadAssetAtPath<AnimationClip>(path).legacy);
        }

        [Test]
        public void AssignNamesAMissingTargetOrClip()
        {
            var path = Make("Target");

            StringAssert.Contains("Target GameObject not found", ClipOps.Assign(P($"{{\"target\":\"NoSuchObject\",\"clipPath\":\"{path}\"}}")).Error);
            StringAssert.Contains("AnimationClip not found", ClipOps.Assign(P($"{{\"target\":\"UcliTestRoot\",\"clipPath\":\"{TempFolder}/None.anim\"}}")).Error);
        }
    }
}
