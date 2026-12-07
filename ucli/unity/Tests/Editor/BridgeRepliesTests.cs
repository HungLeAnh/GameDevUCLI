using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge;

namespace Ucli.Tests
{
    /// <summary>The one adapter from a tool's plain result to the bridge's reply frame.</summary>
    public class BridgeRepliesTests
    {
        [Test]
        public void ASuccessfulResultBecomesASuccessFrameWithItsMessageAndData()
        {
            var data = new JObject { ["n"] = 1 };

            var reply = JObject.Parse(BridgeReplies.From(UcliToolResult.Ok(data, "done")));

            Assert.AreEqual("success", (string)reply["status"]);
            Assert.IsTrue((bool)reply["result"]["success"]);
            Assert.AreEqual("done", (string)reply["result"]["message"]);
            Assert.IsTrue(JToken.DeepEquals(data, reply["result"]["data"]));
        }

        [Test]
        public void AFailedResultBecomesAFailureFrameWithItsError()
        {
            var reply = JObject.Parse(BridgeReplies.From(UcliToolResult.Fail("nope")));

            Assert.IsFalse((bool)reply["result"]["success"]);
            Assert.AreEqual("nope", (string)reply["result"]["error"]);
        }

        [Test]
        public void TheDefaultSuccessMessageIsOk()
        {
            Assert.AreEqual("ok", (string)JObject.Parse(BridgeReplies.From(UcliToolResult.Ok()))["result"]["message"]);
        }

        [Test]
        public void ANullDataLeavesTheDataKeyOut()
        {
            Assert.IsNull(JObject.Parse(BridgeReplies.From(UcliToolResult.Ok()))["result"]["data"]);
        }

        [Test]
        public void AFailedResultCarriesItsDetailData()
        {
            var reply = JObject.Parse(BridgeReplies.From(UcliToolResult.Fail("Compilation failed", new JObject { ["errors"] = new JArray("Line 1: x") })));

            Assert.IsFalse((bool)reply["result"]["success"]);
            Assert.AreEqual("Line 1: x", (string)reply["result"]["data"]["errors"][0]);
        }

        [Test]
        public void APendingResultNamesItsJobThePollTypeAndTheIntervalNextToItsMessageAndData()
        {
            var result = UcliToolResult.Pending("j1", "test.job", 0.5, new JObject { ["status"] = "running" }, "Test job started.");

            var reply = JObject.Parse(BridgeReplies.From(result));

            Assert.IsTrue(result.IsSuccess && result.IsPending);
            Assert.AreEqual("success", (string)reply["status"]);
            Assert.IsTrue((bool)reply["result"]["success"]);
            Assert.AreEqual("Test job started.", (string)reply["result"]["message"]);
            Assert.AreEqual("running", (string)reply["result"]["data"]["status"]);
            Assert.AreEqual("{\"job_id\":\"j1\",\"poll\":\"test.job\",\"interval_s\":0.5}",
                reply["result"]["pending"].ToString(Newtonsoft.Json.Formatting.None));
        }

        [Test]
        public void AFinalResultCarriesNoPendingKey()
        {
            Assert.IsFalse(UcliToolResult.Ok().IsPending);
            Assert.IsNull(JObject.Parse(BridgeReplies.From(UcliToolResult.Ok()))["result"]["pending"]);
        }
    }
}
