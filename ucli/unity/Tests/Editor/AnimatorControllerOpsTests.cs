using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`anim controller-*` (AnimatorController assets) and `anim animator-*` (a scene Animator).</summary>
    public class AnimatorControllerOpsTests : TempAssetTestBase
    {
        private static JObject P(string json) => JObject.Parse(json);

        private static JToken Data(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return result.Data;
        }

        private string MakeController(string name = "Ctl")
        {
            var path = $"{TempFolder}/{name}.controller";
            Data(ControllerOps.Create(P($"{{\"controllerPath\":\"{path}\"}}")));
            return path;
        }

        private string MakeClip(string name = "Clip")
        {
            var path = $"{TempFolder}/{name}.anim";
            AssetDatabase.CreateAsset(new AnimationClip(), path);
            return path;
        }

        private static AnimatorController Load(string path) => AssetDatabase.LoadAssetAtPath<AnimatorController>(path);

        [Test]
        public void CreateMakesAControllerWithABaseLayerAndRefusesToOverwrite()
        {
            var path = $"{TempFolder}/New";

            var data = Data(ControllerOps.Create(P($"{{\"controllerPath\":\"{path}\"}}")));
            var again = ControllerOps.Create(P($"{{\"controllerPath\":\"{path}.controller\"}}"));

            Assert.IsNotNull(Load(path + ".controller"));
            Assert.AreEqual(1, (int)data["layerCount"]);
            Assert.AreEqual(0, (int)data["parameterCount"]);
            Assert.AreEqual("New", (string)data["name"]);
            StringAssert.Contains("already exists", again.Error);
        }

        [Test]
        public void ControllerCommandsNameAControllerThatIsMissing()
        {
            var none = ControllerOps.GetInfo(P("{}"));
            var wrong = ControllerOps.GetInfo(P($"{{\"controllerPath\":\"{TempFolder}/Nope.controller\"}}"));

            StringAssert.Contains("not specified", none.Error);
            StringAssert.Contains("Nope.controller", wrong.Error);
        }

        [Test]
        public void AddParameterRecordsTypeAndDefaultAndRefusesDuplicates()
        {
            var path = MakeController();

            var data = Data(ControllerOps.AddParameter(P($"{{\"controllerPath\":\"{path}\",\"parameterName\":\"Speed\",\"parameterType\":\"float\",\"defaultValue\":2.5}}")));
            Data(ControllerOps.AddParameter(P($"{{\"controllerPath\":\"{path}\",\"parameterName\":\"Go\",\"parameterType\":\"Trigger\"}}")));
            var duplicate = ControllerOps.AddParameter(P($"{{\"controllerPath\":\"{path}\",\"parameterName\":\"Speed\"}}"));
            var unknown = ControllerOps.AddParameter(P($"{{\"controllerPath\":\"{path}\",\"parameterName\":\"X\",\"parameterType\":\"vector\"}}"));

            var parameters = Load(path).parameters;
            Assert.AreEqual("float", (string)data["parameterType"]);
            Assert.AreEqual(1, (int)data["totalParameters"]);
            Assert.AreEqual(2.5f, parameters.First(x => x.name == "Speed").defaultFloat);
            Assert.AreEqual(AnimatorControllerParameterType.Trigger, parameters.First(x => x.name == "Go").type);
            StringAssert.Contains("already exists", duplicate.Error);
            StringAssert.Contains("Unknown parameter type", unknown.Error);
        }

        [Test]
        public void AddStateAssignsTheClipAndTheSpeedAndMakesItDefaultOnRequest()
        {
            var path = MakeController();
            var clip = MakeClip();

            var data = Data(ControllerOps.AddState(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Idle\",\"clipPath\":\"{clip}\",\"speed\":2,\"isDefault\":true}}")));

            var machine = Load(path).layers[0].stateMachine;
            var state = machine.states.Single().state;
            Assert.AreEqual("Idle", state.name);
            Assert.AreEqual(machine.defaultState, state);
            Assert.AreEqual(2f, state.speed);
            Assert.IsNotNull(state.motion);
            Assert.IsTrue((bool)data["hasMotion"]);
            Assert.IsTrue((bool)data["isDefault"]);
        }

        [Test]
        public void AddStateRefusesADuplicateNameAndALayerThatDoesNotExist()
        {
            var path = MakeController();
            Data(ControllerOps.AddState(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Idle\"}}")));

            var duplicate = ControllerOps.AddState(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Idle\"}}"));
            var layer = ControllerOps.AddState(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Run\",\"layerIndex\":4}}"));

            StringAssert.Contains("already exists in layer 0", duplicate.Error);
            StringAssert.Contains("out of range", layer.Error);
        }

        [Test]
        public void AddTransitionLinksStatesWithConditions()
        {
            var path = MakeController();
            Data(ControllerOps.AddParameter(P($"{{\"controllerPath\":\"{path}\",\"parameterName\":\"Speed\"}}")));
            Data(ControllerOps.AddState(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Idle\"}}")));
            Data(ControllerOps.AddState(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Run\"}}")));

            var data = Data(ControllerOps.AddTransition(P(
                $"{{\"controllerPath\":\"{path}\",\"fromState\":\"Idle\",\"toState\":\"Run\",\"hasExitTime\":false,\"duration\":0.1," +
                "\"conditions\":[{\"parameter\":\"Speed\",\"mode\":\"greater\",\"threshold\":0.5}]}")));

            var idle = Load(path).layers[0].stateMachine.states.First(s => s.state.name == "Idle").state;
            var transition = idle.transitions.Single();
            Assert.AreEqual("Run", transition.destinationState.name);
            Assert.IsFalse(transition.hasExitTime);
            Assert.AreEqual(0.1f, transition.duration, 0.0001f);
            Assert.AreEqual(AnimatorConditionMode.Greater, transition.conditions.Single().mode);
            Assert.AreEqual(1, (int)data["conditionCount"]);
        }

        [Test]
        public void AddTransitionFromAnyStateUsesTheMachinesAnyStateList()
        {
            var path = MakeController();
            Data(ControllerOps.AddState(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Hit\"}}")));

            var data = Data(ControllerOps.AddTransition(P($"{{\"controllerPath\":\"{path}\",\"fromState\":\"any\",\"toState\":\"Hit\"}}")));

            Assert.AreEqual("AnyState", (string)data["fromState"]);
            Assert.AreEqual(1, Load(path).layers[0].stateMachine.anyStateTransitions.Length);
        }

        [Test]
        public void AddTransitionNamesTheStateThatIsMissing()
        {
            var path = MakeController();
            Data(ControllerOps.AddState(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Idle\"}}")));

            var result = ControllerOps.AddTransition(P($"{{\"controllerPath\":\"{path}\",\"fromState\":\"Idle\",\"toState\":\"Ghost\"}}"));

            StringAssert.Contains("State 'Ghost' not found", result.Error);
            Assert.AreEqual(0, Load(path).layers[0].stateMachine.states[0].state.transitions.Length);
        }

        [Test]
        public void GetInfoReportsStatesTransitionsAndParameters()
        {
            var path = MakeController();
            Data(ControllerOps.AddParameter(P($"{{\"controllerPath\":\"{path}\",\"parameterName\":\"Speed\"}}")));
            Data(ControllerOps.AddState(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"A\"}}")));
            Data(ControllerOps.AddState(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"B\"}}")));
            Data(ControllerOps.AddTransition(P($"{{\"controllerPath\":\"{path}\",\"fromState\":\"A\",\"toState\":\"B\"}}")));

            var info = Data(ControllerOps.GetInfo(P($"{{\"controllerPath\":\"{path}\"}}")));

            Assert.AreEqual(path, (string)info["path"]);
            Assert.AreEqual(1, (int)info["parameterCount"]);
            var layer = info["layers"][0];
            Assert.AreEqual("Base Layer", (string)layer["name"]);
            Assert.AreEqual(2, (int)layer["stateCount"]);
            Assert.AreEqual("B", (string)layer["states"][0]["transitions"][0]["destinationState"]);
            Assert.AreEqual(JTokenType.Null, layer["states"][0]["motionName"].Type);
        }

        [Test]
        public void LayersCanBeAddedWeightedAndRemovedButNotTheBaseLayer()
        {
            var path = MakeController();

            var added = Data(ControllerOps.AddLayer(P($"{{\"controllerPath\":\"{path}\",\"layerName\":\"Upper\",\"weight\":0.5,\"blendingMode\":\"additive\"}}")));
            Assert.AreEqual(1, (int)added["layerIndex"]);
            Assert.AreEqual("Additive", (string)added["blendingMode"]);
            Assert.AreEqual(AnimatorLayerBlendingMode.Additive, Load(path).layers[1].blendingMode);

            var weighted = Data(ControllerOps.SetLayerWeight(P($"{{\"controllerPath\":\"{path}\",\"layerName\":\"Upper\",\"weight\":0.75}}")));
            Assert.AreEqual(0.75f, (float)weighted["weight"]);
            Assert.AreEqual(0.75f, Load(path).layers[1].defaultWeight);

            var baseByIndex = ControllerOps.RemoveLayer(P($"{{\"controllerPath\":\"{path}\",\"layerIndex\":0}}"));
            var baseByName = ControllerOps.RemoveLayer(P($"{{\"controllerPath\":\"{path}\",\"layerName\":\"Base Layer\"}}"));
            StringAssert.Contains("Cannot remove base layer", baseByIndex.Error);
            StringAssert.Contains("Cannot remove base layer", baseByName.Error);

            var removed = Data(ControllerOps.RemoveLayer(P($"{{\"controllerPath\":\"{path}\",\"layerName\":\"Upper\"}}")));
            Assert.AreEqual(1, (int)removed["layerIndex"]);
            Assert.AreEqual(1, Load(path).layers.Length);
        }

        [Test]
        public void LayerCommandsNeedAnIndexOrANameThatExists()
        {
            var path = MakeController();

            StringAssert.Contains("layerIndex", ControllerOps.RemoveLayer(P($"{{\"controllerPath\":\"{path}\"}}")).Error);
            StringAssert.Contains("Layer 'Nope' not found", ControllerOps.SetLayerWeight(P($"{{\"controllerPath\":\"{path}\",\"layerName\":\"Nope\"}}")).Error);
            StringAssert.Contains("out of range", ControllerOps.SetLayerWeight(P($"{{\"controllerPath\":\"{path}\",\"layerIndex\":5}}")).Error);
        }

        [Test]
        public void BlendTreesAreCreatedAndTakeChildren()
        {
            var path = MakeController();
            var clip = MakeClip();
            Data(ControllerOps.AddParameter(P($"{{\"controllerPath\":\"{path}\",\"parameterName\":\"Speed\"}}")));

            var oneD = Data(ControllerOps.CreateBlendTree1D(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Move1D\",\"blendParameter\":\"Speed\"}}")));
            var twoD = Data(ControllerOps.CreateBlendTree2D(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Move2D\",\"blendParameterX\":\"Speed\",\"blendParameterY\":\"Speed\",\"blendType\":\"FreeformCartesian2D\"}}")));
            Assert.AreEqual("Simple1D", (string)oneD["blendType"]);
            Assert.AreEqual("FreeformCartesian2D", (string)twoD["blendType"]);

            var first = Data(ControllerOps.AddBlendTreeChild(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Move1D\",\"clipPath\":\"{clip}\",\"threshold\":1}}")));
            Data(ControllerOps.AddBlendTreeChild(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Move1D\",\"clipPath\":\"{clip}\",\"threshold\":2}}")));
            var planar = Data(ControllerOps.AddBlendTreeChild(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Move2D\",\"clipPath\":\"{clip}\",\"position\":[1,2]}}")));
            Assert.AreEqual(1, (int)first["childCount"]);
            Assert.AreEqual(2f, (float)planar["position"]["y"]);

            var states = Load(path).layers[0].stateMachine.states.ToDictionary(s => s.state.name, s => (BlendTree)s.state.motion);
            Assert.AreEqual(2, states["Move1D"].children.Length);
            Assert.AreEqual(BlendTreeType.Simple1D, states["Move1D"].blendType);
            Assert.AreEqual("Speed", states["Move1D"].blendParameter);
            Assert.AreEqual(new Vector2(1, 2), states["Move2D"].children[0].position);
        }

        [Test]
        public void BlendTreeChildNeedsABlendTreeStateAndItsThresholdOrPosition()
        {
            var path = MakeController();
            var clip = MakeClip();
            Data(ControllerOps.AddState(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Plain\"}}")));
            Data(ControllerOps.CreateBlendTree1D(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Tree\",\"blendParameter\":\"p\"}}")));
            Data(ControllerOps.CreateBlendTree2D(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Tree2\",\"blendParameterX\":\"x\",\"blendParameterY\":\"y\"}}")));

            var plain = ControllerOps.AddBlendTreeChild(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Plain\",\"clipPath\":\"{clip}\"}}"));
            var noThreshold = ControllerOps.AddBlendTreeChild(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Tree\",\"clipPath\":\"{clip}\"}}"));
            var noPosition = ControllerOps.AddBlendTreeChild(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Tree2\",\"clipPath\":\"{clip}\"}}"));

            StringAssert.Contains("does not have a BlendTree", plain.Error);
            StringAssert.Contains("'threshold' is required", noThreshold.Error);
            StringAssert.Contains("'position' is required", noPosition.Error);
        }

        [Test]
        public void AssignAddsAnAnimatorWhenTheObjectHasNone()
        {
            var path = MakeController();

            var data = Data(ControllerOps.Assign(P($"{{\"controllerPath\":\"{path}\",\"target\":\"UcliTestRoot\"}}")));

            var animator = Root.GetComponent<Animator>();
            Assert.IsNotNull(animator);
            Assert.AreEqual(Load(path), animator.runtimeAnimatorController);
            Assert.AreEqual("UcliTestRoot", (string)data["gameObject"]);
            Assert.AreEqual(path, (string)data["controllerPath"]);
        }

        [Test]
        public void AssignNamesAMissingTarget()
        {
            var path = MakeController();

            StringAssert.Contains("Target GameObject not found", ControllerOps.Assign(P($"{{\"controllerPath\":\"{path}\",\"target\":\"Ghost\"}}")).Error);
        }

        // ---- scene animator ----

        private string SetUpAnimator()
        {
            var path = MakeController("Anim");
            Data(ControllerOps.AddParameter(P($"{{\"controllerPath\":\"{path}\",\"parameterName\":\"Speed\",\"parameterType\":\"float\"}}")));
            Data(ControllerOps.AddParameter(P($"{{\"controllerPath\":\"{path}\",\"parameterName\":\"Alive\",\"parameterType\":\"bool\"}}")));
            Data(ControllerOps.AddState(P($"{{\"controllerPath\":\"{path}\",\"stateName\":\"Idle\"}}")));
            Data(ControllerOps.Assign(P($"{{\"controllerPath\":\"{path}\",\"target\":\"UcliTestRoot\"}}")));
            return path;
        }

        [Test]
        public void GetInfoOfAnAnimatorListsItsControllerParameters()
        {
            SetUpAnimator();

            var info = Data(AnimatorOps.GetInfo(P("{\"target\":\"UcliTestRoot\"}")));

            Assert.AreEqual("UcliTestRoot", (string)info["gameObject"]);
            Assert.IsTrue((bool)info["hasController"]);
            Assert.AreEqual("Anim", (string)info["controllerName"]);
            Assert.AreEqual(2, (int)info["parameterCount"]);
            Assert.AreEqual("Speed", (string)info["parameters"][0]["name"]);
        }

        [Test]
        public void AnimatorCommandsNameAMissingTargetOrAnimator()
        {
            StringAssert.Contains("not found", AnimatorOps.GetInfo(P("{\"target\":\"Ghost\"}")).Error);
            StringAssert.Contains("No Animator component", AnimatorOps.GetInfo(P("{\"target\":\"UcliTestRoot\"}")).Error);
            Assert.IsFalse(AnimatorOps.GetInfo(P("{}")).IsSuccess);
        }

        [Test]
        public void SetParameterInEditModeChangesTheControllersDefault()
        {
            var path = SetUpAnimator();

            var result = AnimatorOps.SetParameter(P("{\"target\":\"UcliTestRoot\",\"parameterName\":\"Speed\",\"value\":1.5}"));
            var flag = AnimatorOps.SetParameter(P("{\"target\":\"UcliTestRoot\",\"parameterName\":\"Alive\",\"parameterType\":\"bool\",\"value\":true}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            StringAssert.Contains("(default value, Edit mode)", result.Message);
            Assert.IsTrue(flag.IsSuccess, flag.Error);
            var parameters = Load(path).parameters;
            Assert.AreEqual(1.5f, parameters.First(x => x.name == "Speed").defaultFloat);
            Assert.IsTrue(parameters.First(x => x.name == "Alive").defaultBool);
        }

        [Test]
        public void SetParameterFailsForAnUnknownParameterOrType()
        {
            SetUpAnimator();

            var unknown = AnimatorOps.SetParameter(P("{\"target\":\"UcliTestRoot\",\"parameterName\":\"Nope\"}"));
            var kind = AnimatorOps.SetParameter(P("{\"target\":\"UcliTestRoot\",\"parameterName\":\"Speed\",\"parameterType\":\"vector\"}"));

            StringAssert.Contains("not found", unknown.Error);
            StringAssert.Contains("Unknown parameter type", kind.Error);
        }

        [Test]
        public void GetParameterReturnsNameTypeAndValue()
        {
            SetUpAnimator();

            var data = Data(AnimatorOps.GetParameter(P("{\"target\":\"UcliTestRoot\",\"parameterName\":\"Speed\"}")));

            Assert.AreEqual("Speed", (string)data["name"]);
            Assert.AreEqual("Float", (string)data["type"]);
            Assert.AreEqual(0f, (float)data["value"]);
            StringAssert.Contains("not found", AnimatorOps.GetParameter(P("{\"target\":\"UcliTestRoot\",\"parameterName\":\"Nope\"}")).Error);
        }

        [Test]
        public void SetSpeedAndSetEnabledChangeTheAnimator()
        {
            SetUpAnimator();
            var animator = Root.GetComponent<Animator>();

            var speed = AnimatorOps.SetSpeed(P("{\"target\":\"UcliTestRoot\",\"speed\":2.5}"));
            var off = AnimatorOps.SetEnabled(P("{\"target\":\"UcliTestRoot\",\"enabled\":false}"));

            Assert.AreEqual(2.5f, animator.speed);
            Assert.IsFalse(animator.enabled);
            StringAssert.Contains("2.5", speed.Message);
            StringAssert.Contains("disabled", off.Message);
        }

        [Test]
        public void PlayAndCrossfadeRequireAStateName()
        {
            SetUpAnimator();

            StringAssert.Contains("stateName", AnimatorOps.Play(P("{\"target\":\"UcliTestRoot\"}")).Error);
            StringAssert.Contains("stateName", AnimatorOps.Crossfade(P("{\"target\":\"UcliTestRoot\"}")).Error);
        }
    }
}
