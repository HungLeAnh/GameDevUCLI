#if UCLI_MCP_FOR_UNITY
// MCP for Unity is optional: this adapter compiles only while the package is installed (asmdef versionDefines).
using MCPForUnity.Editor.Helpers;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;

namespace Ucli.Tests
{
    /// <summary>The MCP adapter: tool names and reply shapes are the wire contract of the ucli client.</summary>
    public class UcliMcpToolsTests
    {
        [Test]
        public void ASuccessfulResultBecomesASuccessResponseWithItsMessageAndData()
        {
            var data = new JObject { ["n"] = 1 };

            var reply = (SuccessResponse)UcliMcpReply.From(UcliToolResult.Ok(data, "done"));

            Assert.AreEqual("done", reply.Message);
            Assert.AreSame(data, reply.Data);
        }

        [Test]
        public void AFailedResultBecomesAnErrorResponseWithItsError()
        {
            var reply = (ErrorResponse)UcliMcpReply.From(UcliToolResult.Fail("nope"));

            Assert.AreEqual("nope", reply.Error);
        }

        [Test]
        public void TheDefaultSuccessMessageIsOk()
        {
            Assert.AreEqual("ok", ((SuccessResponse)UcliMcpReply.From(UcliToolResult.Ok())).Message);
        }

        [Test]
        public void EachToolAnswersThroughItsOps()
        {
            var reply = (ErrorResponse)UcliAssetsTool.HandleCommand(new JObject { ["action"] = "deps" });

            StringAssert.Contains("path is required", reply.Error);
        }

        [Test]
        public void TheToolNamesAreTheClientsWireNames()
        {
            CollectionAssert.AreEquivalent(
                new[] { "ucli_reflect", "ucli_console", "ucli_assets", "ucli_prefab", "ucli_missing" },
                UcliMcpRegistration.ToolNames);
        }

        [Test]
        public void EveryToolIsSwitchedOn()
        {
            foreach (var name in UcliMcpRegistration.ToolNames) Assert.IsTrue(UcliMcpRegistration.IsToolEnabled(name), name);
        }
    }
}
#endif
