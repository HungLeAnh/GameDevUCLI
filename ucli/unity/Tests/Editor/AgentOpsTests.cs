using System.Collections;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Ucli.Tests
{
    /// <summary>Op dispatch on the main thread, minus the server: a request goes in, its framed reply comes out.</summary>
    public class AgentOpsTests : UiTestBase
    {
        private AgentState _state;

        [SetUp]
        public void CreateState()
        {
            _state = new AgentState();
        }

        private (JObject reply, IEnumerator routine) Run(string type, JObject parameters = null)
        {
            var request = new AgentRequest(type, parameters ?? new JObject());
            var routine = AgentOps.Handle(request, _state);
            return (request.IsDone ? JObject.Parse(request.Reply.Result) : null, routine);
        }

        private static JToken Result(JObject reply) => reply["result"];

        [Test]
        public void ThereIsNoJsonPingOpBecauseThePingIsAFrameTheServerAnswers()
        {
            StringAssert.Contains("unknown op 'ping'", (string)Result(Run("ping").reply)["error"]);
        }

        [Test]
        public void AnImmediateOpIsAnsweredInItsCallAndLeavesNoCoroutine()
        {
            var table = new AgentOpTable().Immediate("hi", (request, state) => request.Complete(null, "hello"));
            var request = new AgentRequest("hi", new JObject());

            var routine = AgentOps.Dispatch(table, request, _state);

            Assert.IsNull(routine);
            Assert.AreEqual("hello", (string)JObject.Parse(request.Reply.Result)["result"]["message"]);
        }

        [Test]
        public void ADeferredOpHandsBackItsCoroutineAndAnswersWhenItIsStepped()
        {
            var table = new AgentOpTable().Deferred("later", (request, state) => AnswerOnSecondStep(request));
            var request = new AgentRequest("later", new JObject());

            var routine = AgentOps.Dispatch(table, request, _state);

            Assert.IsNotNull(routine);
            Assert.IsFalse(request.IsDone);
            while (routine.MoveNext()) { }
            Assert.AreEqual("later", (string)JObject.Parse(request.Reply.Result)["result"]["message"]);
        }

        private static IEnumerator AnswerOnSecondStep(AgentRequest request)
        {
            yield return null;
            request.Complete(null, "later");
        }

        [Test]
        public void AnExceptionFromAnImmediateOpFailsTheRequest()
        {
            var table = new AgentOpTable().Immediate("bad", (request, state) => throw new AgentOpException("nope"));
            var request = new AgentRequest("bad", new JObject());

            AgentOps.Dispatch(table, request, _state);

            Assert.AreEqual("nope", (string)JObject.Parse(request.Reply.Result)["result"]["error"]);
        }

        [Test]
        public void TheUnknownOpErrorListsTheRegisteredTypes()
        {
            var table = new AgentOpTable().Immediate("a", (r, s) => { }).Deferred("b", (r, s) => null);
            var request = new AgentRequest("zzz", new JObject());

            AgentOps.Dispatch(table, request, _state);

            StringAssert.Contains("(a|b)", (string)JObject.Parse(request.Reply.Result)["result"]["error"]);
        }

        [Test]
        public void ARequiredParamIsTrimmedAndAMissingOneIsRejected()
        {
            var request = new AgentRequest("x", new JObject { ["target"] = "  Btn  " });

            Assert.AreEqual("Btn", request.Required("target"));
            var ex = Assert.Throws<AgentOpException>(() => request.Required("other"));
            Assert.AreEqual("other is required", ex.Message);
        }

        [Test]
        public void AFlagIsFalseUnlessSet()
        {
            var request = new AgentRequest("x", new JObject { ["force"] = true });

            Assert.IsTrue(request.Flag("force"));
            Assert.IsFalse(request.Flag("gone"));
        }

        [Test]
        public void ExtraFieldsKeepTheOrderSent()
        {
            var request = new AgentRequest("x", new JObject { ["extra"] = new JObject { ["b"] = "S:B.x", ["a"] = "S:A.y" } });

            CollectionAssert.AreEqual(new[] { "b", "a" }, new System.Collections.Generic.List<string>(request.ExtraFields().Keys));
        }

        [Test]
        public void AnUnknownOpFailsAndNamesTheKnownOnes()
        {
            var result = Result(Run("explode").reply);

            Assert.IsFalse((bool)result["success"]);
            StringAssert.Contains("ui", (string)result["error"]);
        }

        [Test]
        public void GetReturnsTheFormattedValueLikeTheBridgeTool()
        {
            var result = Result(Run("get", new JObject { ["expr"] = "S:SampleBehaviour.health" }).reply);

            Assert.AreEqual("10", (string)result["data"]["value"]);
        }

        [Test]
        public void SetAssignsThroughUcliPath()
        {
            Run("set", new JObject { ["expr"] = "S:SampleBehaviour.health", ["value"] = "33" });

            Assert.AreEqual(33, Sample.health);
        }

        [Test]
        public void AnAssetPathIsRefusedAsEditorOnly()
        {
            var result = Result(Run("get", new JObject { ["expr"] = "A:Assets/x.asset" }).reply);

            Assert.IsFalse((bool)result["success"]);
            StringAssert.Contains("Editor only", (string)result["error"]);
        }

        [Test]
        public void AReflectionErrorFailsTheRequestWithItsMessage()
        {
            var result = Result(Run("get", new JObject { ["expr"] = "S:SampleBehaviour.nope" }).reply);

            Assert.IsFalse((bool)result["success"]);
            StringAssert.Contains("nope", (string)result["error"]);
        }

        [Test]
        public void UiReturnsTheRenderedScanAndKeepsItForIdLookups()
        {
            MakeButton(MakeCanvas("Popup"), "Btn_Claim", "CLAIM");

            var data = Result(Run("ui").reply)["data"];

            StringAssert.Contains("#1 [b] Btn_Claim \"CLAIM\"", (string)data["text"]);
            Assert.AreEqual("Btn_Claim", _state.LastScan.ById(1).Name);
        }

        [Test]
        public void HereReturnsTheHereLineWithExtraFields()
        {
            var data = Result(Run("here", new JObject { ["extra"] = new JObject { ["hp"] = "S:SampleBehaviour.health" } }).reply)["data"];

            StringAssert.EndsWith(" hp=10", (string)data["here"]);
        }

        [Test]
        public void ClickOnAnAmbiguousTargetFailsListingTheCandidates()
        {
            var canvas = MakeCanvas("Popup");
            MakeButton(canvas, "Btn_Left", "OK");
            MakeButton(canvas, "Btn_Right", "OK");

            var (reply, routine) = Run("click", new JObject { ["target"] = "OK" });

            Assert.IsNull(routine);
            StringAssert.Contains("ambiguous", (string)Result(reply)["error"]);
            Assert.AreEqual(2, ((JArray)Result(reply)["data"]).Count);
            StringAssert.Contains("Btn_Left", (string)Result(reply)["data"][0]);
        }

        [Test]
        public void ClickOnANonInteractableTargetIsRefused()
        {
            var button = MakeButton(MakeCanvas("Popup"), "Btn_Close");
            button.interactable = false;
            var clicked = 0;
            button.onClick.AddListener(() => clicked++);

            var (reply, _) = Run("click", new JObject { ["target"] = "Btn_Close" });

            StringAssert.Contains("not interactable", (string)Result(reply)["error"]);
            Assert.AreEqual(0, clicked);
        }

        [Test]
        public void ClickWithForceDispatchesThenSettlesBeforeReplying()
        {
            var probe = MakeClickable<PointerProbe>(MakeCanvas("Popup"), "Card");

            var (reply, routine) = Run("click", new JObject { ["target"] = "Card", ["force"] = true, ["settle_ms"] = 0 });

            Assert.IsNull(reply, "the reply waits for the settle delay");
            Assert.IsNotNull(routine);
            CollectionAssert.AreEqual(new[] { "down", "up", "click" }, probe.Events);
        }

        [Test]
        public void ClickOnNothingFailsWithNoMatch()
        {
            MakeButton(MakeCanvas("Popup"), "Btn_A");

            StringAssert.Contains("no UI element", (string)Result(Run("click", new JObject { ["target"] = "Zzz" }).reply)["error"]);
        }

        // ---- blocked targets (the raycast is injected: see UiOcclusionTests) --------------------

        private PointerProbe CardUnderAnOverlay()
        {
            var canvas = MakeCanvas("Popup");
            var probe = MakeClickable<PointerProbe>(canvas, "Card");
            var overlay = MakeImage(canvas, "Overlay", 400);
            _state.LastScan = ScanWithRaycast(TopmostOf(overlay), all: true);
            return probe;
        }

        [Test]
        public void ClickOnABlockedTargetIsRefusedWithoutForce()
        {
            var probe = CardUnderAnOverlay();

            var (reply, routine) = Run("click", new JObject { ["target"] = "#1" });

            Assert.IsNull(routine);
            StringAssert.Contains("blocked by Overlay", (string)Result(reply)["error"]);
            CollectionAssert.IsEmpty(probe.Events);
        }

        [Test]
        public void ClickOnABlockedTargetWithForceIsDispatched()
        {
            var probe = CardUnderAnOverlay();

            Run("click", new JObject { ["target"] = "#1", ["force"] = true, ["settle_ms"] = 0 });

            CollectionAssert.AreEqual(new[] { "down", "up", "click" }, probe.Events);
        }

        // ---- validation names request params, not CLI flags ---------------------------------

        [Test]
        public void ARefusalNamesTheForceParameter()
        {
            CardUnderAnOverlay();

            var error = (string)Result(Run("click", new JObject { ["target"] = "#1" }).reply)["error"];

            StringAssert.Contains("force", error);
            StringAssert.DoesNotContain("--", error);
        }

        [TestCase(5, 70, "max_w must be 16..4096")]
        [TestCase(540, 0, "quality must be 1..100")]
        public void ShotParametersAreValidatedByTheirParameterNames(int maxWidth, int quality, string expected)
        {
            var result = Result(Run("shot", new JObject { ["max_w"] = maxWidth, ["quality"] = quality }).reply);

            Assert.IsFalse((bool)result["success"]);
            Assert.AreEqual(expected, (string)result["error"]);
        }

        [Test]
        public void AMissingRequiredParameterIsNamed()
        {
            Assert.AreEqual("target is required", (string)Result(Run("click").reply)["error"]);
        }
    }
}
