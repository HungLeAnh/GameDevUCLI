using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`phys get-settings|set-settings|get-collision-matrix|set-collision-matrix`; the settings are put back after each test.</summary>
    public class PhysicsSettingsOpsTests : PhysicsTestBase
    {
        private Vector3 _gravity;
        private Vector2 _gravity2D;
        private float _bounceThreshold;
        private bool _ignored;

        [SetUp]
        public void Remember()
        {
            _gravity = Physics.gravity;
            _gravity2D = Physics2D.gravity;
            _bounceThreshold = Physics.bounceThreshold;
            _ignored = Physics.GetIgnoreLayerCollision(8, 9);
        }

        [TearDown]
        public void Restore()
        {
            Physics.gravity = _gravity;
            Physics2D.gravity = _gravity2D;
            Physics.bounceThreshold = _bounceThreshold;
            Physics.IgnoreLayerCollision(8, 9, _ignored);
        }

        [Test]
        public void GetSettingsAnswersTheGoldenKeysInOrder()
        {
            var result = PhysicsSettingsOps.GetSettings(P("{}"));

            AssertOk(result);
            CollectionAssert.AreEqual(new[]
            {
                "dimension", "gravity", "defaultContactOffset", "sleepThreshold", "defaultSolverIterations", "defaultSolverVelocityIterations",
                "bounceThreshold", "defaultMaxAngularSpeed", "queriesHitTriggers", "queriesHitBackfaces", "simulationMode", "autoSyncTransforms",
            }, ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual("3d", (string)result.Data["dimension"]);
            Assert.AreEqual(Physics.gravity.y, (float)result.Data["gravity"][1], 1e-5f);
        }

        [Test]
        public void GetSettingsForTwoDHasItsOwnKeys()
        {
            var result = PhysicsSettingsOps.GetSettings(P("{\"dimension\":\"2d\"}"));

            AssertOk(result);
            var keys = ((JObject)result.Data).Properties().Select(p => p.Name).ToArray();
            CollectionAssert.AreEqual(new[] { "dimension", "gravity", "velocityIterations", "positionIterations", "queriesHitTriggers", "queriesStartInColliders", "callbacksOnDisable", "autoSyncTransforms" }, keys);
            Assert.AreEqual(2, ((JArray)result.Data["gravity"]).Count);
        }

        [Test]
        public void GetSettingsRefusesAnUnknownDimension()
        {
            Assert.AreEqual("Invalid dimension: 'x'. Use '3d' or '2d'.", PhysicsSettingsOps.GetSettings(P("{\"dimension\":\"x\"}")).Error);
        }

        [Test]
        public void SetSettingsChangesTheValuesAndNamesThem()
        {
            var result = PhysicsSettingsOps.SetSettings(P("{\"settings\":{\"gravity\":[0,-3,0],\"bounceThreshold\":4}}"));

            AssertOk(result);
            CollectionAssert.AreEqual(new[] { "gravity", "bounceThreshold" }, result.Data["changed"].Select(t => (string)t).ToArray());
            Assert.AreEqual(new Vector3(0, -3, 0), Physics.gravity);
            Assert.AreEqual(4f, Physics.bounceThreshold);
        }

        [Test]
        public void SetSettingsWithAnUnknownNameChangesNothing()
        {
            var result = PhysicsSettingsOps.SetSettings(P("{\"settings\":{\"bounceThreshold\":9,\"wind\":1}}"));

            Assert.AreEqual("Unknown 3D physics setting(s): wind.", result.Error);
            Assert.AreEqual(_bounceThreshold, Physics.bounceThreshold);
        }

        [Test]
        public void AValueOfTheWrongTypeIsRefusedBeforeAnyIsApplied()
        {
            var result = PhysicsSettingsOps.SetSettings(P("{\"settings\":{\"gravity\":[0,-3,0],\"bounceThreshold\":\"high\"}}"));

            Assert.AreEqual("'bounceThreshold' must be a number, got 'high'.", result.Error);
            Assert.AreEqual(_gravity, Physics.gravity);
            Assert.AreEqual(_bounceThreshold, Physics.bounceThreshold);
        }

        [Test]
        public void ABadGravityAfterAGoodValueChangesNothing()
        {
            var result = PhysicsSettingsOps.SetSettings(P("{\"settings\":{\"bounceThreshold\":9,\"gravity\":[0,1]}}"));

            Assert.AreEqual("3D gravity requires [x, y, z] array.", result.Error);
            Assert.AreEqual(_bounceThreshold, Physics.bounceThreshold);
        }

        [Test]
        public void SetSettingsNeedsAnObjectAndAValidGravity()
        {
            Assert.AreEqual("'settings' parameter is required and must be a non-empty object.", PhysicsSettingsOps.SetSettings(P("{}")).Error);
            Assert.AreEqual("3D gravity requires [x, y, z] array.", PhysicsSettingsOps.SetSettings(P("{\"settings\":{\"gravity\":[0,1]}}")).Error);
        }

        [Test]
        public void SetSettingsForTwoDChangesPhysics2D()
        {
            var result = PhysicsSettingsOps.SetSettings(P("{\"dimension\":\"2d\",\"settings\":{\"gravity\":[1,-2]}}"));

            AssertOk(result);
            Assert.AreEqual(new Vector2(1, -2), Physics2D.gravity);
        }

        [Test]
        public void TheCollisionMatrixListsNamedLayersAndLowerTriangleRows()
        {
            var result = PhysicsSettingsOps.GetCollisionMatrix(P("{}"));

            AssertOk(result);
            var layers = (JArray)result.Data["layers"];
            Assert.AreEqual("Default", (string)layers[0]["name"]);
            var matrix = (JObject)result.Data["matrix"];
            CollectionAssert.AreEqual(new[] { "Default" }, ((JObject)matrix["Default"]).Properties().Select(p => p.Name).ToArray());
            Assert.IsTrue((bool)matrix["Default"]["Default"]);
        }

        [Test]
        public void SetCollisionMatrixSwitchesAPairByIndexOrName()
        {
            var result = PhysicsSettingsOps.SetCollisionMatrix(P("{\"layer_a\":8,\"layer_b\":9,\"collide\":false}"));

            AssertOk(result);
            Assert.IsTrue(Physics.GetIgnoreLayerCollision(8, 9));
            Assert.IsFalse((bool)result.Data["collide"]);
            CollectionAssert.AreEqual(new[] { "layer_a", "layer_b", "collide", "dimension" }, ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());

            AssertOk(PhysicsSettingsOps.SetCollisionMatrix(P("{\"layer_a\":8,\"layer_b\":9}")));
            Assert.IsFalse(Physics.GetIgnoreLayerCollision(8, 9), "collide defaults to true");
        }

        [Test]
        public void SetCollisionMatrixNamesALayerThatDoesNotExist()
        {
            Assert.AreEqual("'layer_b' parameter is required.", PhysicsSettingsOps.SetCollisionMatrix(P("{\"layer_a\":0}")).Error);
            Assert.AreEqual("Invalid layer_a: '99'. Layer not found or out of range.", PhysicsSettingsOps.SetCollisionMatrix(P("{\"layer_a\":99,\"layer_b\":0}")).Error);
            Assert.AreEqual("Invalid layer_b: 'NoSuchLayer'. Layer not found or out of range.", PhysicsSettingsOps.SetCollisionMatrix(P("{\"layer_a\":0,\"layer_b\":\"NoSuchLayer\"}")).Error);
        }
    }
}
