using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Ucli.Tests
{
    /// <summary>The envelope's `timeout_ms`: a number within [1 ms, 1 h], otherwise the default.</summary>
    public class FramedConversationTests
    {
        [TestCase("{\"timeout_ms\": NaN}")]
        [TestCase("{\"timeout_ms\": Infinity}")]
        [TestCase("{\"timeout_ms\": -Infinity}")]
        [TestCase("{\"timeout_ms\": \"5000\"}")]
        [TestCase("{}")]
        public void ATimeoutThatIsNotAFiniteNumberIsTheDefault(string envelope)
        {
            Assert.AreEqual(FramedConversation.DefaultTimeoutMs, FramedConversation.TimeoutOf(JObject.Parse(envelope)));
        }

        [TestCase("{\"timeout_ms\": 2500}", 2500)]
        [TestCase("{\"timeout_ms\": 2500.7}", 2500)]
        [TestCase("{\"timeout_ms\": 0}", 1)]
        [TestCase("{\"timeout_ms\": -5}", 1)]
        [TestCase("{\"timeout_ms\": 1e300}", 3600000)]
        public void AFiniteTimeoutIsKeptWithinOneMillisecondAndOneHour(string envelope, int expected)
        {
            Assert.AreEqual(expected, FramedConversation.TimeoutOf(JObject.Parse(envelope)));
        }
    }
}
