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
    }
}
