using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`phys get-rigidbody|configure-rigidbody|apply-force`: the golden shapes, Undo, and the errors that name the problem.</summary>
    public class RigidbodyOpsTests : PhysicsTestBase
    {
        private GameObject _body;

        [SetUp]
        public void MakeBody() => _body = Cube("GoldenBody", new Vector3(0, 5, 0), body: true);

        [Test]
        public void GetAnswersTheBodyStateInTheGoldenOrder()
        {
            var result = RigidbodyOps.Get(P("{\"target\":\"GoldenBody\"}"));

            AssertOk(result);
            var data = (JObject)result.Data;
            var keys = data.Properties().Select(p => p.Name).ToList();
            CollectionAssert.AreEqual(new[]
            {
                "target", "instanceID", "dimension", "mass", "linearDamping", "angularDamping", "useGravity", "isKinematic", "position",
                "rotation", "velocity", "angularVelocity", "interpolation", "collisionDetectionMode", "constraints", "isSleeping",
                "centerOfMass", "maxAngularVelocity",
            }, keys.Where(k => k != "maxLinearVelocity").ToArray());
            Assert.AreEqual(ObjectIds.Of(_body), (int)data["instanceID"]);
            Assert.AreEqual("3d", (string)data["dimension"]);
            Assert.AreEqual(1f, (float)data["mass"]);
            CollectionAssert.AreEqual(new[] { 0f, 5f, 0f }, Floats(data["position"]));
            Assert.AreEqual(4, ((JArray)data["rotation"]).Count);
        }

        [Test]
        public void GetByInstanceIdFindsTheSameBody()
        {
            var result = RigidbodyOps.Get(P($"{{\"target\":\"{ObjectIds.Of(_body)}\"}}"));

            AssertOk(result);
            Assert.AreEqual("GoldenBody", (string)result.Data["target"]);
        }

        [Test]
        public void GetNamesAnObjectThatIsNotThereOrHasNoBody()
        {
            Assert.AreEqual("GameObject not found: 'Nobody'.", RigidbodyOps.Get(P("{\"target\":\"Nobody\"}")).Error);
            Cube("NoBody", Vector3.zero);
            Assert.AreEqual("No Rigidbody or Rigidbody2D found on 'NoBody'.", RigidbodyOps.Get(P("{\"target\":\"NoBody\"}")).Error);
            Assert.AreEqual("'target' parameter is required.", RigidbodyOps.Get(P("{}")).Error);
        }

        [Test]
        public void GetOfATwoDBodyAnswersItsOwnFields()
        {
            var go = Empty("Flat");
            go.AddComponent<Rigidbody2D>();

            var result = RigidbodyOps.Get(P("{\"target\":\"Flat\"}"));

            AssertOk(result);
            Assert.AreEqual("2d", (string)result.Data["dimension"]);
            Assert.AreEqual("Dynamic", (string)result.Data["bodyType"]);
            Assert.AreEqual(2, ((JArray)result.Data["position"]).Count);
        }

        [Test]
        public void ConfigureSetsTheFieldsAndAnswersWhatChanged()
        {
            var result = RigidbodyOps.Configure(P("{\"target\":\"GoldenBody\",\"properties\":{\"mass\":2,\"useGravity\":false,\"constraints\":\"FreezePositionX\"}}"));

            AssertOk(result);
            CollectionAssert.AreEqual(new[] { "target", "dimension", "changed" }, ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            CollectionAssert.AreEqual(new[] { "mass", "useGravity", "constraints" }, result.Data["changed"].Select(t => (string)t).ToArray());
            var body = _body.GetComponent<Rigidbody>();
            Assert.AreEqual(2f, body.mass, 1e-4f);
            Assert.IsFalse(body.useGravity);
            Assert.AreEqual(RigidbodyConstraints.FreezePositionX, body.constraints);
        }

        [Test]
        public void ConfigureAcceptsDragAsTheDampingName()
        {
            var result = RigidbodyOps.Configure(P("{\"target\":\"GoldenBody\",\"properties\":{\"drag\":0.5}}"));

            AssertOk(result);
            CollectionAssert.AreEqual(new[] { "linearDamping" }, result.Data["changed"].Select(t => (string)t).ToArray());
        }

        [Test]
        public void ConfigureWithAnUnknownNameChangesNothing()
        {
            var result = RigidbodyOps.Configure(P("{\"target\":\"GoldenBody\",\"properties\":{\"mass\":9,\"wobble\":1}}"));

            Assert.AreEqual("Unknown Rigidbody property(ies): wobble.", result.Error);
            Assert.AreEqual(1f, _body.GetComponent<Rigidbody>().mass, 1e-4f);
        }

        [Test]
        public void ConfigureNeedsNonEmptyProperties()
        {
            Assert.AreEqual("'properties' parameter is required and must be a non-empty object.", RigidbodyOps.Configure(P("{\"target\":\"GoldenBody\"}")).Error);
        }

        [Test]
        public void ConfigureNamesAnInvalidEnumValue()
        {
            var result = RigidbodyOps.Configure(P("{\"target\":\"GoldenBody\",\"properties\":{\"interpolation\":\"Sideways\"}}"));

            Assert.AreEqual("Invalid interpolation value: 'Sideways'. Valid: None, Interpolate, Extrapolate.", result.Error);
        }

        [Test]
        public void ConfigureIsOneUndoStep()
        {
            UnityEditor.Undo.IncrementCurrentGroup();
            RigidbodyOps.Configure(P("{\"target\":\"GoldenBody\",\"properties\":{\"mass\":7}}"));
            Assert.AreEqual(7f, _body.GetComponent<Rigidbody>().mass, 1e-4f);

            UnityEditor.Undo.PerformUndo();

            Assert.AreEqual(1f, _body.GetComponent<Rigidbody>().mass, 1e-4f);
        }

        [Test]
        public void ApplyForceReportsWhatItAppliedInTheGoldenShape()
        {
            var result = RigidbodyOps.ApplyForce(P("{\"target\":\"GoldenBody\",\"force\":[0,1,0]}"));

            AssertOk(result);
            CollectionAssert.AreEqual(new[] { "target", "dimension", "force_type", "force_mode", "force" },
                ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual("normal", (string)result.Data["force_type"]);
            Assert.AreEqual("Force", (string)result.Data["force_mode"]);
        }

        [Test]
        public void ApplyForceNeedsAForceOrATorque()
        {
            Assert.AreEqual("Either 'force' or 'torque' (or both) must be provided.", RigidbodyOps.ApplyForce(P("{\"target\":\"GoldenBody\"}")).Error);
        }

        [Test]
        public void ApplyForceRefusesAKinematicBody()
        {
            _body.GetComponent<Rigidbody>().isKinematic = true;

            var result = RigidbodyOps.ApplyForce(P("{\"target\":\"GoldenBody\",\"force\":[0,1,0]}"));

            Assert.AreEqual("Cannot apply force to kinematic Rigidbody on 'GoldenBody'.", result.Error);
        }

        [Test]
        public void ApplyForceNamesAModeThatDoesNotExist()
        {
            var result = RigidbodyOps.ApplyForce(P("{\"target\":\"GoldenBody\",\"force\":[0,1,0],\"force_mode\":\"Shove\"}"));

            Assert.AreEqual("Invalid ForceMode: 'Shove'. Valid values: Force, Impulse, Acceleration, VelocityChange.", result.Error);
        }

        [Test]
        public void AnExplosionNeedsItsThreeValues()
        {
            Assert.AreEqual("'explosion_force' is required for explosion force type.",
                RigidbodyOps.ApplyForce(P("{\"target\":\"GoldenBody\",\"force_type\":\"explosion\"}")).Error);

            var ok = RigidbodyOps.ApplyForce(P("{\"target\":\"GoldenBody\",\"force_type\":\"explosion\",\"explosion_force\":10,\"explosion_position\":[0,0,0],\"explosion_radius\":20}"));
            AssertOk(ok);
            Assert.AreEqual("explosion", (string)ok.Data["force_type"]);
        }

        [Test]
        public void AForceTypeThatIsNeitherIsRefused()
        {
            Assert.AreEqual("Unknown force_type: 'gust'. Valid types: normal, explosion.",
                RigidbodyOps.ApplyForce(P("{\"target\":\"GoldenBody\",\"force_type\":\"gust\"}")).Error);
        }
    }
}
