using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`vfx line-*`: replies in the shapes of the goldens (tests/live/goldens/atlantis/vfx/line-*).</summary>
    public class LineOpsTests : SceneTestBase
    {
        private LineRenderer _line;

        private static JObject P(string json) => JObject.Parse(json);

        private static void AssertOk(UcliToolResult result, string message)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(message, result.Message);
            Assert.IsNull(result.Data);
        }

        [SetUp]
        public void AddLine()
        {
            _line = Root.AddComponent<LineRenderer>();
        }

        private JObject Args(string rest = null) => P("{\"target\":\"UcliTestRoot\",\"searchMethod\":\"by_name\"" + (rest == null ? "" : "," + rest) + "}");

        [Test]
        public void SetPositionsReplacesEveryPoint()
        {
            var result = LineOps.SetPositions(Args("\"positions\":[[0,0,0],[1,1,0],[2,0,0]]"));

            AssertOk(result, "Set 3 positions");
            Assert.AreEqual(3, _line.positionCount);
            Assert.AreEqual(new Vector3(1, 1, 0), _line.GetPosition(1));
        }

        [Test]
        public void SetPositionsNeedsAList()
        {
            var result = LineOps.SetPositions(Args());

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("Positions array required", result.Error);
        }

        [Test]
        public void AddPositionAppendsAndNamesTheIndex()
        {
            LineOps.SetPositions(Args("\"positions\":[[0,0,0],[1,0,0],[2,0,0]]"));

            var result = LineOps.AddPosition(Args("\"position\":[3,1,0]"));

            AssertOk(result, "Added position at index 3");
            Assert.AreEqual(new Vector3(3, 1, 0), _line.GetPosition(3));
        }

        [Test]
        public void SetPositionMovesOnePointAndRefusesABadIndex()
        {
            LineOps.SetPositions(Args("\"positions\":[[0,0,0],[1,0,0]]"));

            AssertOk(LineOps.SetPosition(Args("\"index\":0,\"position\":[0,0,1]")), "Set position at index 0");
            Assert.AreEqual(new Vector3(0, 0, 1), _line.GetPosition(0));
            var bad = LineOps.SetPosition(Args("\"index\":5,\"position\":[0,0,1]"));
            Assert.IsFalse(bad.IsSuccess);
            Assert.AreEqual("Invalid index 5", bad.Error);
        }

        [Test]
        public void ClearCountsWhatItRemoved()
        {
            LineOps.SetPositions(Args("\"positions\":[[0,0,0],[1,0,0],[2,0,0],[3,0,0]]"));

            AssertOk(LineOps.Clear(Args()), "Cleared 4 positions");
            Assert.AreEqual(0, _line.positionCount);
        }

        [Test]
        public void GetInfoAnswersTheFieldsTheGoldenShows()
        {
            LineOps.SetPositions(Args("\"positions\":[[0,0,0],[1,1,0]]"));

            var result = LineOps.GetInfo(Args());

            Assert.IsTrue(result.IsSuccess, result.Error);
            var data = (JObject)result.Data;
            CollectionAssert.AreEqual(
                new[] { "gameObject", "positionCount", "positions", "startWidth", "endWidth", "loop", "useWorldSpace", "alignment", "textureMode",
                        "numCornerVertices", "numCapVertices", "generateLightingData", "material", "shadowCastingMode", "receiveShadows",
                        "lightProbeUsage", "reflectionProbeUsage", "sortingOrder", "sortingLayerName", "renderingLayerMask" },
                data.Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual(1.0, (double)data["positions"][1]["x"], 1e-6);
            Assert.AreEqual(2, (int)data["positionCount"]);
        }

        [Test]
        public void SetWidthAndSetColorNameWhatTheyChanged()
        {
            AssertOk(LineOps.SetWidth(Args("\"startWidth\":0.2,\"endWidth\":0.1")), "Updated: startWidth, endWidth");
            Assert.AreEqual(0.2f, _line.startWidth, 1e-6f);
            AssertOk(LineOps.SetColor(Args("\"startColor\":[1,0,0,1],\"endColor\":[0,0,1,1]")), "Updated: startColor, endColor");
            Assert.AreEqual(Color.red, _line.startColor);
        }

        [Test]
        public void SetPropertiesSetsLoopAndWorldSpace()
        {
            var result = LineOps.SetProperties(Args("\"loop\":true,\"useWorldSpace\":false"));

            AssertOk(result, "Updated: loop, useWorldSpace");
            Assert.IsTrue(_line.loop);
            Assert.IsFalse(_line.useWorldSpace);
        }

        [Test]
        public void SetMaterialWithoutAnAssetSaysWhichMaterialIsMissing()
        {
            var result = LineOps.SetMaterial(Args("\"materialPath\":\"Assets/__ucli_live/NoSuch.mat\""));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("Material not found: Assets/__ucli_live/NoSuch.mat", result.Error);
        }

        [Test]
        public void SetMaterialWithNoPathAssignsTheDefaultMaterial()
        {
            var result = LineOps.SetMaterial(Args());

            Assert.IsTrue(result.IsSuccess, result.Error);
            StringAssert.StartsWith("Auto-assigned default material: ", result.Message);
            Assert.IsNotNull(_line.sharedMaterial);
        }

        [Test]
        public void CreateLineMakesTwoPoints()
        {
            AssertOk(LineOps.CreateLine(Args("\"start\":[0,0,0],\"end\":[5,0,0],\"width\":0.3")), "Created line");

            Assert.AreEqual(2, _line.positionCount);
            Assert.AreEqual(new Vector3(5, 0, 0), _line.GetPosition(1));
            Assert.AreEqual(0.3f, _line.endWidth, 1e-6f);
        }

        [Test]
        public void CreateCircleMakesALoopOfPointsOnTheRadius()
        {
            AssertOk(LineOps.CreateCircle(Args("\"center\":[0,0,0],\"radius\":2,\"segments\":8")), "Created circle with 8 segments");

            Assert.AreEqual(8, _line.positionCount);
            Assert.IsTrue(_line.loop);
            for (var i = 0; i < 8; i++) Assert.AreEqual(2f, _line.GetPosition(i).magnitude, 1e-4f);
        }

        [Test]
        public void CreateArcMakesSegmentsPlusOnePointsBetweenTheAngles()
        {
            AssertOk(LineOps.CreateArc(Args("\"radius\":2,\"startAngle\":0,\"endAngle\":90,\"segments\":4")), "Created arc with 4 segments");

            Assert.AreEqual(5, _line.positionCount);
            Assert.IsFalse(_line.loop);
            Assert.AreEqual(2f, _line.GetPosition(0).magnitude, 1e-4f);
        }

        [Test]
        public void CreateBezierIsCubicWithASecondControlPointAndQuadraticWithout()
        {
            AssertOk(LineOps.CreateBezier(Args("\"start\":[0,0,0],\"end\":[4,0,0],\"controlPoint1\":[1,2,0],\"controlPoint2\":[3,2,0],\"segments\":4")), "Created cubic Bezier");
            Assert.AreEqual(5, _line.positionCount);
            Assert.AreEqual(new Vector3(4, 0, 0), _line.GetPosition(4));

            AssertOk(LineOps.CreateBezier(Args("\"start\":[0,0,0],\"end\":[4,0,0],\"controlPoint1\":[2,2,0],\"segments\":2")), "Created quadratic Bezier");
            Assert.AreEqual(new Vector3(2, 1, 0), _line.GetPosition(1));
        }

        [Test]
        public void ACommandOnAnObjectWithoutALineSaysSo()
        {
            var result = LineOps.GetInfo(P("{\"target\":\"Hidden\",\"searchMethod\":\"by_name\"}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("LineRenderer not found", result.Error);
        }
    }
}
