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

            Assert.AreEqual("x", ParamReader.TextOf(p, "a"));
            Assert.IsNull(ParamReader.TextOf(p, "n"));
            Assert.IsNull(ParamReader.TextOf(p, "missing"));
            Assert.AreEqual("5", ParamReader.TextOf(p, "i"));
        }

        [Test]
        public void FlagReadsABoolOrTheStringsTrueAndFalse()
        {
            var p = JObject.Parse("{\"a\":true,\"b\":\"false\",\"c\":\"True\"}");

            Assert.AreEqual(true, ParamReader.FlagOf(p, "a"));
            Assert.AreEqual(false, ParamReader.FlagOf(p, "b"));
            Assert.AreEqual(true, ParamReader.FlagOf(p, "c"));
            Assert.IsNull(ParamReader.FlagOf(p, "missing"));
        }

        [Test]
        public void NumberReadsAnIntFromANumberOrANumericString()
        {
            var p = JObject.Parse("{\"a\":7,\"b\":\"-8\",\"c\":\"x\"}");

            Assert.AreEqual(7, ParamReader.IntOf(p, "a"));
            Assert.AreEqual(-8, ParamReader.IntOf(p, "b"));
            Assert.IsNull(ParamReader.IntOf(p, "c"));
        }

        [Test]
        public void TheReadsAcceptSnakeAndCamelSpellingsOfAKey()
        {
            var p = JObject.Parse("{\"search_method\":\"by_id\",\"includeInactive\":\"true\",\"page_size\":\"5\"}");

            Assert.AreEqual("by_id", ParamReader.TextOf(p, "searchMethod"));
            Assert.AreEqual(true, ParamReader.FlagOf(p, "include_inactive"));
            Assert.AreEqual(5, ParamReader.IntOf(p, "pageSize"));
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
