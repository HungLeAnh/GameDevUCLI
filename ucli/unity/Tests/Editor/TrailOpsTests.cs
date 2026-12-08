using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`vfx trail-*`: replies in the shapes of the goldens (tests/live/goldens/atlantis/vfx/trail-*).</summary>
    public class TrailOpsTests : SceneTestBase
    {
        private TrailRenderer _trail;

        private static JObject P(string json) => JObject.Parse(json);

        private static void AssertOk(UcliToolResult result, string message)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(message, result.Message);
            Assert.IsNull(result.Data);
        }

        [SetUp]
        public void AddTrail()
        {
            _trail = Root.AddComponent<TrailRenderer>();
        }

        private JObject Args(string rest = null) => P("{\"target\":\"UcliTestRoot\",\"searchMethod\":\"by_name\"" + (rest == null ? "" : "," + rest) + "}");

        [Test]
        public void GetInfoAnswersTheFieldsTheGoldenShows()
        {
            var result = TrailOps.GetInfo(Args());

            Assert.IsTrue(result.IsSuccess, result.Error);
            CollectionAssert.AreEqual(
                new[] { "gameObject", "time", "startWidth", "endWidth", "minVertexDistance", "emitting", "autodestruct", "positionCount", "alignment",
                        "textureMode", "numCornerVertices", "numCapVertices", "generateLightingData", "material", "shadowCastingMode", "receiveShadows",
                        "lightProbeUsage", "reflectionProbeUsage", "sortingOrder", "sortingLayerName", "renderingLayerMask" },
                ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
        }

        [Test]
        public void SetTimeAnswersTheSecondsWithoutADecimalPoint()
        {
            AssertOk(TrailOps.SetTime(Args("\"time\":2")), "Set trail time to 2s");
            Assert.AreEqual(2f, _trail.time, 1e-6f);
        }

        [Test]
        public void SetWidthAndSetColorNameWhatTheyChanged()
        {
            AssertOk(TrailOps.SetWidth(Args("\"startWidth\":0.3,\"endWidth\":0")), "Updated: startWidth, endWidth");
            Assert.AreEqual(0.3f, _trail.startWidth, 1e-6f);
            AssertOk(TrailOps.SetColor(Args("\"startColor\":[1,1,1,1],\"endColor\":[1,1,1,0]")), "Updated: startColor, endColor");
            Assert.AreEqual(0f, _trail.endColor.a, 1e-6f);
        }

        [Test]
        public void ASingleColorFadesTheEndToTransparent()
        {
            AssertOk(TrailOps.SetColor(Args("\"color\":[1,0,0,1]")), "Updated: color");

            Assert.AreEqual(1f, _trail.startColor.a, 1e-6f);
            Assert.AreEqual(0f, _trail.endColor.a, 1e-6f);
        }

        [Test]
        public void SetPropertiesSetsTheDistanceAndAutodestruct()
        {
            AssertOk(TrailOps.SetProperties(Args("\"minVertexDistance\":0.2,\"autodestruct\":false")), "Updated: minVertexDistance, autodestruct");
            Assert.AreEqual(0.2f, _trail.minVertexDistance, 1e-6f);
        }

        [Test]
        public void SetMaterialWithoutAnAssetSaysWhichMaterialIsMissing()
        {
            var result = TrailOps.SetMaterial(Args("\"materialPath\":\"Assets/__ucli_live/NoSuch.mat\""));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("Material not found: Assets/__ucli_live/NoSuch.mat", result.Error);
        }

        [Test]
        public void EmitAddsAPointAndClearRemovesIt()
        {
            AssertOk(TrailOps.Emit(Args("\"position\":[0,1,0]")), "Emitted at (0, 1, 0)");
            Assert.AreEqual(1, _trail.positionCount);

            AssertOk(TrailOps.Clear(Args()), "Trail cleared");
            Assert.AreEqual(0, _trail.positionCount);
        }

        [Test]
        public void ACommandOnAnObjectWithoutATrailSaysSo()
        {
            var result = TrailOps.GetInfo(P("{\"target\":\"Hidden\",\"searchMethod\":\"by_name\"}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("TrailRenderer not found", result.Error);
        }
    }
}
