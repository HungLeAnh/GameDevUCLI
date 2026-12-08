using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// pb reads its values from `properties` (an object or a JSON string), else from the top level, under either spelling
    /// (`faceIndices` / `face_indices`). No ProBuilder needed.
    /// </summary>
    public class ProBuilderParamsTests
    {
        private static ProBuilderParams P(string json) => new ProBuilderParams(JObject.Parse(json));

        [Test]
        public void AValueUnderPropertiesWinsOverTheTopLevel()
        {
            var p = P("{\"distance\":1,\"properties\":{\"distance\":2}}");

            Assert.AreEqual(2f, p.Float(0.5f, "distance"));
        }

        [Test]
        public void AValueMissingFromPropertiesIsReadFromTheTopLevel()
        {
            var p = P("{\"materialPath\":\"Assets/M.mat\",\"properties\":{\"faceIndices\":[0]}}");

            Assert.AreEqual("Assets/M.mat", p.Text("materialPath"));
            CollectionAssert.AreEqual(new[] { 0 }, p.Ints("faceIndices"));
        }

        [Test]
        public void PropertiesMayArriveAsAJsonString()
        {
            var p = P("{\"properties\":\"{\\\"shapeType\\\":\\\"Cube\\\",\\\"size\\\":2}\"}");

            Assert.AreEqual("Cube", p.Text("shapeType"));
            Assert.AreEqual(2f, p.Float(0f, "size"));
        }

        [Test]
        public void SnakeCaseSpellingsAreTheSameKey()
        {
            var p = P("{\"properties\":{\"face_indices\":[1,2],\"extrude_height\":3}}");

            CollectionAssert.AreEqual(new[] { 1, 2 }, p.Ints("faceIndices"));
            Assert.AreEqual(3f, p.Float(1f, "extrudeHeight"));
        }

        [Test]
        public void TheFirstPresentAliasIsUsedAndAbsentValuesFallBack()
        {
            var p = P("{\"properties\":{\"neighborRadius\":0.2}}");

            Assert.AreEqual(0.2f, p.Float(0.01f, "radius", "neighborRadius"));
            Assert.AreEqual(7, p.Int(7, "count"));
            Assert.IsTrue(p.Bool(true, "asGroup"));
            Assert.IsNull(p.Ints("vertexIndices"));
            Assert.IsNull(p.Vector("offset"));
        }

        [Test]
        public void IndicesMayArriveAsAJsonString()
        {
            CollectionAssert.AreEqual(new[] { 3, 4 }, P("{\"faceIndices\":\"[3,4]\"}").Ints("faceIndices"));
        }

        [Test]
        public void IndicesThatAreNotIntegersNameTheKey()
        {
            var error = Assert.Throws<ProBuilderError>(() => P("{\"faceIndices\":[\"x\"]}").Ints("faceIndices"));

            StringAssert.Contains("faceIndices", error.Message);
        }

        [Test]
        public void ANumberThatIsNotANumberNamesTheKey()
        {
            var error = Assert.Throws<ProBuilderError>(() => P("{\"distance\":\"far\"}").Float(0.5f, "distance"));

            StringAssert.Contains("distance", error.Message);
        }

        [Test]
        public void AVectorIsReadFromAnArrayOrAnObject()
        {
            Assert.AreEqual(new Vector3(1, 2, 3), P("{\"offset\":[1,2,3]}").Vector("offset"));
            Assert.AreEqual(new Vector3(1, 2, 3), P("{\"offset\":{\"x\":1,\"y\":2,\"z\":3}}").Vector("offset"));
            Assert.Throws<ProBuilderError>(() => P("{\"offset\":[1,2]}").Vector("offset"));
        }

        [Test]
        public void AnEdgeIsAPairOfVertexIndicesAsAnArrayOrAnObject()
        {
            Assert.AreEqual((0, 1), ProBuilderParams.EdgePair(JToken.Parse("[0,1]"), "edge"));
            Assert.AreEqual((2, 3), ProBuilderParams.EdgePair(JToken.Parse("{\"a\":2,\"b\":3}"), "edge"));
            Assert.Throws<ProBuilderError>(() => ProBuilderParams.EdgePair(JToken.Parse("[0]"), "edge"));
        }

        [Test]
        public void TargetsAreAListFromAnArrayOrACommaSeparatedText()
        {
            CollectionAssert.AreEqual(new[] { "A", "B" }, P("{\"targets\":[\"A\",\"B\"]}").Strings("targets"));
            CollectionAssert.AreEqual(new[] { "A", "B" }, P("{\"properties\":{\"targets\":\"A, B\"}}").Strings("targets"));
            Assert.IsNull(P("{}").Strings("targets"));
        }

        [Test]
        public void TheTargetAndSearchMethodAreTopLevelKeys()
        {
            var p = P("{\"target\":\"Box\",\"searchMethod\":\"by_path\"}");

            Assert.AreEqual("Box", p.Target);
            Assert.AreEqual("by_path", p.SearchMethod);
        }
    }
}
