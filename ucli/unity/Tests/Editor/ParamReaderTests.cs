using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    public class ParamReaderTests
    {
        [Test]
        public void TextReadsAStringAndSkipsAbsentOrNullKeys()
        {
            var p = JObject.Parse("{\"a\":\"x\",\"n\":null,\"i\":5}");

            Assert.AreEqual("x", ParamReader.Text(p, "a"));
            Assert.IsNull(ParamReader.Text(p, "n"));
            Assert.IsNull(ParamReader.Text(p, "missing"));
            Assert.AreEqual("5", ParamReader.Text(p, "i"));
        }

        [Test]
        public void FlagReadsABoolOrTheStringsTrueAndFalse()
        {
            var p = JObject.Parse("{\"a\":true,\"b\":\"false\",\"c\":\"True\"}");

            Assert.AreEqual(true, ParamReader.Flag(p, "a"));
            Assert.AreEqual(false, ParamReader.Flag(p, "b"));
            Assert.AreEqual(true, ParamReader.Flag(p, "c"));
            Assert.IsNull(ParamReader.Flag(p, "missing"));
        }

        [Test]
        public void NumberReadsAnIntFromANumberOrANumericString()
        {
            var p = JObject.Parse("{\"a\":7,\"b\":\"-8\",\"c\":\"x\"}");

            Assert.AreEqual(7, ParamReader.Int(p, "a"));
            Assert.AreEqual(-8, ParamReader.Int(p, "b"));
            Assert.IsNull(ParamReader.Int(p, "c"));
        }

        [TestCase("[1,2,3]", 1f, 2f, 3f)]
        [TestCase("{\"x\":4,\"y\":5,\"z\":6}", 4f, 5f, 6f)]
        [TestCase("\"7, 8, 9\"", 7f, 8f, 9f)]
        public void AVectorIsAnArrayAnObjectOrACommaSeparatedString(string json, float x, float y, float z)
        {
            var ok = ParamReader.TryVector3(JToken.Parse(json), out var vector, out var error);

            Assert.IsTrue(ok, error);
            Assert.AreEqual(new Vector3(x, y, z), vector);
        }

        [Test]
        public void ABadVectorIsAnErrorNamingTheValue()
        {
            Assert.IsFalse(ParamReader.TryVector3(JToken.Parse("[1,2]"), out _, out var error));
            StringAssert.Contains("[1,2]", error);
        }
    }
}
