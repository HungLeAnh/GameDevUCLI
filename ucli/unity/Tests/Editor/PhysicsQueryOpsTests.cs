using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`phys raycast|raycast-all|linecast|shapecast|overlap`: replies in the shapes of the goldens (tests/live/goldens/*/phys/).</summary>
    public class PhysicsQueryOpsTests : PhysicsTestBase
    {
        [SetUp]
        public void Layout()
        {
            // The golden layout: a cube whose top is at y=5.5 and two bodies on the ground at y=0.
            Cube("QueryHigh", new Vector3(0, 5, 0));
            Cube("QueryLow", new Vector3(0, 0, 0));
        }

        [Test]
        public void RaycastAnswersTheFirstHitInTheGoldenShape()
        {
            var result = QueryOps.Raycast(P("{\"origin\":[0,10,0],\"direction\":[0,-1,0],\"max_distance\":100}"));

            AssertOk(result);
            var data = (JObject)result.Data;
            CollectionAssert.AreEqual(new[] { "hit", "point", "normal", "distance", "gameObject", "instanceID", "collider_type" },
                data.Properties().Select(p => p.Name).ToArray());
            Assert.IsTrue((bool)data["hit"]);
            Assert.AreEqual("QueryHigh", (string)data["gameObject"]);
            Assert.AreEqual("BoxCollider", (string)data["collider_type"]);
            Assert.AreEqual(4.5f, (float)data["distance"], 1e-4f);
            CollectionAssert.AreEqual(new[] { 0f, 5.5f, 0f }, Floats(data["point"]));
            CollectionAssert.AreEqual(new[] { 0f, 1f, 0f }, Floats(data["normal"]));
        }

        [Test]
        public void RaycastThatMissesAnswersHitFalseOnly()
        {
            var result = QueryOps.Raycast(P("{\"origin\":[50,10,0],\"direction\":[0,-1,0]}"));

            AssertOk(result);
            CollectionAssert.AreEqual(new[] { "hit" }, ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            Assert.IsFalse((bool)result.Data["hit"]);
        }

        [Test]
        public void RaycastNeedsAnOriginAndADirection()
        {
            Assert.AreEqual("'origin' parameter is required (array of floats).", QueryOps.Raycast(P("{\"direction\":[0,-1,0]}")).Error);
            Assert.AreEqual("'direction' parameter is required (array of floats).", QueryOps.Raycast(P("{\"origin\":[0,0,0]}")).Error);
            Assert.AreEqual("3D raycast 'origin' requires [x, y, z].", QueryOps.Raycast(P("{\"origin\":[0,0],\"direction\":[0,-1,0]}")).Error);
        }

        [Test]
        public void ADimensionThatIsNeitherIsRefused()
        {
            var result = QueryOps.Raycast(P("{\"dimension\":\"4d\",\"origin\":[0,0,0],\"direction\":[0,-1,0]}"));

            Assert.AreEqual("Invalid dimension: '4d'. Use '3d' or '2d'.", result.Error);
        }

        [Test]
        public void ALayerMaskThatNamesNoLayerIsAnError()
        {
            var result = RaycastThroughTheTable("{\"origin\":[0,10,0],\"direction\":[0,-1,0],\"layer_mask\":\"NoSuchLayer\"}");

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("NoSuchLayer", result.Error);
        }

        [Test]
        public void RaycastAllListsEveryHitNearestFirstWithoutAHitFlag()
        {
            Cube("QueryFarther", new Vector3(0, -3, 0));

            var result = QueryOps.RaycastAll(P("{\"origin\":[0,10,0],\"direction\":[0,-1,0],\"max_distance\":100}"));

            AssertOk(result);
            var data = (JObject)result.Data;
            Assert.AreEqual(3, (int)data["hit_count"]);
            var hits = (JArray)data["hits"];
            CollectionAssert.AreEqual(new[] { "QueryHigh", "QueryLow", "QueryFarther" }, hits.Select(h => (string)h["gameObject"]).ToArray());
            CollectionAssert.AreEqual(new[] { "point", "normal", "distance", "gameObject", "instanceID", "collider_type" },
                ((JObject)hits[0]).Properties().Select(p => p.Name).ToArray());
        }

        [Test]
        public void LinecastStopsAtTheFirstColliderOnTheSegment()
        {
            var result = QueryOps.Linecast(P("{\"start\":[0,10,0],\"end\":[0,-10,0]}"));

            AssertOk(result);
            Assert.AreEqual("QueryHigh", (string)result.Data["gameObject"]);
            Assert.AreEqual(4.5f, (float)result.Data["distance"], 1e-4f);
        }

        [Test]
        public void LinecastNeedsStartAndEnd()
        {
            Assert.AreEqual("'start' parameter is required (array of floats).", QueryOps.Linecast(P("{\"end\":[0,0,0]}")).Error);
            Assert.AreEqual("'end' parameter is required (array of floats).", QueryOps.Linecast(P("{\"start\":[0,0,0]}")).Error);
        }

        [Test]
        public void ASphereCastHitsEarlierByItsRadius()
        {
            var result = QueryOps.Shapecast(P("{\"shape\":\"sphere\",\"size\":0.5,\"origin\":[0,10,0],\"direction\":[0,-1,0],\"max_distance\":100}"));

            AssertOk(result);
            Assert.AreEqual("QueryHigh", (string)result.Data["gameObject"]);
            Assert.AreEqual(4.0f, (float)result.Data["distance"], 1e-3f);
        }

        [Test]
        public void ABoxCastNeedsThreeHalfExtents()
        {
            var result = QueryOps.Shapecast(P("{\"shape\":\"box\",\"size\":[1,1],\"origin\":[0,10,0],\"direction\":[0,-1,0]}"));

            Assert.AreEqual("3D box shapecast 'size' requires [halfX, halfY, halfZ].", result.Error);
        }

        [Test]
        public void AShapecastNamesWhatIsMissing()
        {
            Assert.AreEqual("'shape' parameter is required (sphere, box, capsule for 3D; circle, box, capsule for 2D).",
                QueryOps.Shapecast(P("{\"origin\":[0,0,0],\"direction\":[0,-1,0]}")).Error);
            Assert.AreEqual("'size' parameter is required.",
                QueryOps.Shapecast(P("{\"shape\":\"sphere\",\"origin\":[0,0,0],\"direction\":[0,-1,0]}")).Error);
            Assert.AreEqual("Unknown 3D shape: 'cone'. Valid: sphere, box, capsule.",
                QueryOps.Shapecast(P("{\"shape\":\"cone\",\"size\":1,\"origin\":[0,0,0],\"direction\":[0,-1,0]}")).Error);
        }

        [Test]
        public void OverlapListsTheCollidersInsideTheShape()
        {
            var result = QueryOps.Overlap(P("{\"shape\":\"sphere\",\"position\":[0,0,0],\"size\":1}"));

            AssertOk(result);
            var colliders = (JArray)result.Data["colliders"];
            CollectionAssert.AreEqual(new[] { "QueryLow" }, colliders.Select(c => (string)c["gameObject"]).ToArray());
            CollectionAssert.AreEqual(new[] { "gameObject", "instanceID", "collider_type" }, ((JObject)colliders[0]).Properties().Select(p => p.Name).ToArray());
        }

        [Test]
        public void OverlapWithABoxAndACapsule()
        {
            var box = QueryOps.Overlap(P("{\"shape\":\"box\",\"position\":[0,5,0],\"size\":[1,1,1]}"));
            var capsule = QueryOps.Overlap(P("{\"shape\":\"capsule\",\"position\":[0,5,0],\"size\":{\"radius\":0.5,\"height\":2,\"direction\":1}}"));

            Assert.AreEqual("QueryHigh", (string)box.Data["colliders"][0]["gameObject"]);
            Assert.AreEqual("QueryHigh", (string)capsule.Data["colliders"][0]["gameObject"]);
        }

        [Test]
        public void OverlapAnswersAnEmptyListWhenNothingIsInside()
        {
            var result = QueryOps.Overlap(P("{\"shape\":\"sphere\",\"position\":[100,100,100],\"size\":1}"));

            AssertOk(result);
            Assert.AreEqual(0, ((JArray)result.Data["colliders"]).Count);
        }

        [Test]
        public void OverlapNeedsShapePositionAndSize()
        {
            Assert.AreEqual("'position' parameter is required (array of floats).", QueryOps.Overlap(P("{\"shape\":\"sphere\",\"size\":1}")).Error);
            Assert.AreEqual("'size' parameter is required.", QueryOps.Overlap(P("{\"shape\":\"sphere\",\"position\":[0,0,0]}")).Error);
        }

        [Test]
        public void ATwoDRaycastUsesTwoComponentVectors()
        {
            var go = Empty("Flat");
            go.transform.position = new Vector3(0, 0, 0);
            go.AddComponent<BoxCollider2D>();

            var hit = QueryOps.Raycast(P("{\"dimension\":\"2d\",\"origin\":[0,10],\"direction\":[0,-1]}"));
            var tooShort = QueryOps.Raycast(P("{\"dimension\":\"2d\",\"origin\":[0],\"direction\":[0,-1]}"));

            AssertOk(hit);
            Assert.AreEqual("Flat", (string)hit.Data["gameObject"]);
            Assert.AreEqual("BoxCollider2D", (string)hit.Data["collider_type"]);
            Assert.AreEqual(2, ((JArray)hit.Data["point"]).Count);
            Assert.AreEqual("2D raycast 'origin' requires [x, y].", tooShort.Error);
        }

        private static Ucli.Editor.UcliToolResult RaycastThroughTheTable(string json)
        {
            var table = new Ucli.Editor.Bridge.BridgeToolTable();
            PhysicsTools.Register(table);
            Assert.IsTrue(table.TryGet("phys.raycast", out var entry));
            return entry.Handler(JObject.Parse(json));
        }
    }
}
