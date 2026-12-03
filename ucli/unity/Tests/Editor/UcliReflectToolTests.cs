using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;

namespace Ucli.Tests
{
    /// <summary>The bridge adapter: parameter handling and response shapes. The reflection itself is covered in UcliPathTests.</summary>
    public class UcliReflectToolTests : SceneTestBase
    {
        private static JObject Call(string action, string expr, params (string key, JToken value)[] extra)
        {
            var request = new JObject { ["action"] = action, ["expr"] = expr };
            foreach (var (key, value) in extra) request[key] = value;
            return request;
        }

        private static string Error(UcliToolResult response) => response.Error;

        private static JObject Data(UcliToolResult response) => (JObject)response.Data;

        [Test]
        public void GetReturnsTheFormattedValue()
        {
            var response = UcliReflectToolOps.Run(Call("get", "S:SampleBehaviour.health"));
            Assert.AreEqual("10", (string)Data(response)["value"]);
        }

        [Test]
        public void SetAssignsThenReturnsTheValueReadBack()
        {
            var response = UcliReflectToolOps.Run(Call("set", "S:SampleBehaviour.health", ("value", "41")));
            Assert.AreEqual(41, Sample.health);
            Assert.AreEqual("41", (string)Data(response)["value"]);
        }

        [Test]
        public void SetAcceptsANonStringJsonValue()
        {
            UcliReflectToolOps.Run(Call("set", "S:SampleBehaviour.health", ("value", 12)));
            Assert.AreEqual(12, Sample.health);
        }

        [Test]
        public void DumpReturnsTheDumpText()
        {
            var response = UcliReflectToolOps.Run(Call("dump", "S:SampleBehaviour", ("depth", 1)));
            StringAssert.Contains("health: 10", (string)Data(response)["text"]);
        }

        [Test]
        public void FindReturnsTheTotalAndTheLimitedItems()
        {
            Hidden.AddComponent<SampleBehaviour>();
            var response = UcliReflectToolOps.Run(Call("find", "SampleBehaviour", ("limit", 1)));
            Assert.AreEqual(2, (int)Data(response)["total"]);
            Assert.AreEqual(1, ((JArray)Data(response)["items"]).Count);
        }

        [Test]
        public void InvokeReturnsTheFormattedResult()
        {
            var response = UcliReflectToolOps.Run(Call("invoke", "S:SampleBehaviour.Add(2,3)"));
            Assert.AreEqual("5", (string)Data(response)["value"]);
        }

        [Test]
        public void InvokeOfAVoidMethodSucceedsWithoutData()
        {
            var response = UcliReflectToolOps.Run(Call("invoke", "S:SampleBehaviour.Ping()"));
            Assert.IsTrue(response.IsSuccess);
            Assert.IsTrue(Sample.pinged);
        }

        [Test]
        public void APathErrorBecomesAFailureWithTheMessage()
        {
            var response = UcliReflectToolOps.Run(Call("get", "S:SampleBehaviour.other.health"));
            StringAssert.Contains("null at .other", Error(response));
        }

        [Test]
        public void AnUnknownActionIsRejectedListingTheValidOnes()
        {
            StringAssert.Contains("get|set|dump|find|invoke", Error(UcliReflectToolOps.Run(Call("explode", "T:Mathf"))));
        }

        [Test]
        public void ASetWithoutAValueIsRejected()
        {
            StringAssert.Contains("value", Error(UcliReflectToolOps.Run(Call("set", "S:SampleBehaviour.health"))));
        }
    }
}
