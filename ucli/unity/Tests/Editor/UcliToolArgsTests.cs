using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;

namespace Ucli.Tests
{
    public class UcliToolArgsTests
    {
        [Test]
        public void ActionIsLowerCased()
        {
            Assert.AreEqual("deps", UcliToolArgs.Action(new JObject { ["action"] = "DEPS" }));
        }

        [Test]
        public void ActionFallsBackToTheDefault()
        {
            Assert.AreEqual("scan", UcliToolArgs.Action(new JObject(), "scan"));
        }

        [Test]
        public void ActionOfNullParamsIsTheDefault()
        {
            Assert.AreEqual("scan", UcliToolArgs.Action(null, "scan"));
            Assert.AreEqual("", UcliToolArgs.Action(null));
        }

        [Test]
        public void LimitDefaultsTo200AndReadsAnExplicitValue()
        {
            Assert.AreEqual(200, UcliToolArgs.Limit(null));
            Assert.AreEqual(200, UcliToolArgs.Limit(new JObject()));
            Assert.AreEqual(7, UcliToolArgs.Limit(new JObject { ["limit"] = 7 }));
        }

        [Test]
        public void NormalizeTurnsNullIntoAnEmptyObject()
        {
            Assert.IsNotNull(UcliToolArgs.Normalize(null));
            var given = new JObject { ["a"] = 1 };
            Assert.AreSame(given, UcliToolArgs.Normalize(given));
        }

        [Test]
        public void UnknownActionNamesTheValidOnes()
        {
            Assert.AreEqual("unknown action 'x' (a|b)", UcliToolArgs.UnknownAction("x", "a|b"));
        }

        [Test]
        public void MissingToolOpsToleratesNullParams()
        {
            Assert.IsTrue(UcliMissingOps.Run(null).IsSuccess);
        }
    }
}
