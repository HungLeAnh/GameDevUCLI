using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`phys add-joint|configure-joint|remove-joint`: the golden shapes and the Unity-side effect of each.</summary>
    public class JointOpsTests : PhysicsTestBase
    {
        private GameObject _body;

        [SetUp]
        public void MakeBody() => _body = Cube("GoldenBody", new Vector3(0, 5, 0), body: true);

        [Test]
        public void AddAFixedJointAnswersItsTypeAndIds()
        {
            var result = JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"fixed\"}"));

            AssertOk(result);
            var data = (JObject)result.Data;
            CollectionAssert.AreEqual(new[] { "jointType", "instanceID", "gameObjectInstanceID" }, data.Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual("FixedJoint", (string)data["jointType"]);
            Assert.AreEqual(ObjectIds.Of(_body), (int)data["gameObjectInstanceID"]);
            Assert.IsNotNull(_body.GetComponent<FixedJoint>());
        }

        [Test]
        public void AddWithAConnectedBodyLinksThem()
        {
            var other = Cube("Other", new Vector3(3, 5, 0), body: true);

            var result = JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"hinge\",\"connected_body\":\"Other\"}"));

            AssertOk(result);
            Assert.AreSame(other.GetComponent<Rigidbody>(), _body.GetComponent<HingeJoint>().connectedBody);
        }

        [Test]
        public void AddSetsTheGivenProperties()
        {
            var result = JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"spring\",\"properties\":{\"spring\":42}}"));

            AssertOk(result);
            Assert.AreEqual(42f, _body.GetComponent<SpringJoint>().spring);
        }

        [Test]
        public void AddNamesWhatIsWrong()
        {
            Assert.AreEqual("Unknown 3D joint type: 'rope'. Valid types: fixed, hinge, spring, character, configurable.",
                JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"rope\"}")).Error);
            Assert.AreEqual("Target GameObject 'Nobody' not found.", JointOps.Add(P("{\"target\":\"Nobody\",\"joint_type\":\"fixed\"}")).Error);
            Cube("Still", Vector3.zero);
            Assert.AreEqual("Target 'Still' has no Rigidbody or Rigidbody2D. Add one before adding a joint.",
                JointOps.Add(P("{\"target\":\"Still\",\"joint_type\":\"fixed\"}")).Error);
            Assert.AreEqual("Connected body GameObject 'Nobody' not found.",
                JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"fixed\",\"connected_body\":\"Nobody\"}")).Error);
            Assert.IsNull(_body.GetComponent<Joint>(), "a refused add leaves no joint behind");
        }

        [Test]
        public void ADimensionThatTheTargetCannotServeIsRefused()
        {
            Assert.AreEqual("Target 'GoldenBody' has no Rigidbody2D.", JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"fixed\",\"dimension\":\"2d\"}")).Error);
        }

        [Test]
        public void ATwoDBodyGetsATwoDJoint()
        {
            var flat = Empty("Flat");
            flat.AddComponent<Rigidbody2D>();

            var result = JointOps.Add(P("{\"target\":\"Flat\",\"joint_type\":\"distance\"}"));

            AssertOk(result);
            Assert.AreEqual("DistanceJoint2D", (string)result.Data["jointType"]);
        }

        [Test]
        public void ConfigureSetsPropertiesOnTheOnlyJoint()
        {
            JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"fixed\"}"));

            var result = JointOps.Configure(P("{\"target\":\"GoldenBody\",\"properties\":{\"breakForce\":100}}"));

            AssertOk(result);
            CollectionAssert.AreEqual(new[] { "jointType", "configured", "instanceID" }, ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            CollectionAssert.AreEqual(new[] { "properties" }, result.Data["configured"].Select(t => (string)t).ToArray());
            Assert.AreEqual(100f, _body.GetComponent<FixedJoint>().breakForce);
        }

        [Test]
        public void ConfigureAHingeMotorLimitsAndSpring()
        {
            JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"hinge\"}"));

            var result = JointOps.Configure(P("{\"target\":\"GoldenBody\",\"motor\":{\"targetVelocity\":90,\"force\":5},\"limits\":{\"min\":-30,\"max\":30},\"spring\":{\"spring\":10}}"));

            AssertOk(result);
            var hinge = _body.GetComponent<HingeJoint>();
            Assert.IsTrue(hinge.useMotor);
            Assert.AreEqual(90f, hinge.motor.targetVelocity);
            Assert.IsTrue(hinge.useLimits);
            Assert.AreEqual(30f, hinge.limits.max);
            Assert.IsTrue(hinge.useSpring);
            CollectionAssert.AreEqual(new[] { "motor", "limits", "spring" }, result.Data["configured"].Select(t => (string)t).ToArray());
        }

        [Test]
        public void ConfigureAMotorOnAJointThatHasNoneIsRefused()
        {
            JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"fixed\"}"));

            var result = JointOps.Configure(P("{\"target\":\"GoldenBody\",\"motor\":{\"force\":1}}"));

            Assert.AreEqual("Motor configuration is only supported on HingeJoint, not FixedJoint.", result.Error);
        }

        [Test]
        public void ConfigureWithSeveralJointsNeedsAType()
        {
            JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"fixed\"}"));
            JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"hinge\"}"));

            Assert.AreEqual("Multiple joints found on 'GoldenBody' (2 total). Specify 'joint_type' to target a specific joint.",
                JointOps.Configure(P("{\"target\":\"GoldenBody\",\"properties\":{\"breakForce\":1}}")).Error);
            AssertOk(JointOps.Configure(P("{\"target\":\"GoldenBody\",\"joint_type\":\"hinge\",\"properties\":{\"breakForce\":1}}")));
        }

        [Test]
        public void AComponentIndexNeedsAJointTypeAndAnExistingJoint()
        {
            JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"fixed\"}"));

            Assert.AreEqual("component_index requires joint_type to be specified.",
                JointOps.Configure(P("{\"target\":\"GoldenBody\",\"component_index\":0}")).Error);
            Assert.AreEqual("component_index 3 out of range. Found 1 joint(s) on 'GoldenBody'.",
                JointOps.Configure(P("{\"target\":\"GoldenBody\",\"joint_type\":\"fixed\",\"component_index\":3,\"properties\":{\"breakForce\":1}}")).Error);
        }

        [Test]
        public void RemoveByTypeTakesOutThatJointAndCountsIt()
        {
            JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"fixed\"}"));

            var result = JointOps.Remove(P("{\"target\":\"GoldenBody\",\"joint_type\":\"fixed\"}"));

            AssertOk(result);
            CollectionAssert.AreEqual(new[] { "removedCount", "gameObjectInstanceID" }, ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual(1, (int)result.Data["removedCount"]);
            Assert.IsNull(_body.GetComponent<FixedJoint>());
        }

        [Test]
        public void RemoveWithoutATypeTakesOutEveryJoint()
        {
            JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"fixed\"}"));
            JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"hinge\"}"));

            var result = JointOps.Remove(P("{\"target\":\"GoldenBody\"}"));

            Assert.AreEqual(2, (int)result.Data["removedCount"]);
            Assert.IsNull(_body.GetComponent<Joint>());
        }

        [Test]
        public void RemoveWhenThereAreNoneSaysSo()
        {
            Assert.AreEqual("No joints found on 'GoldenBody'.", JointOps.Remove(P("{\"target\":\"GoldenBody\"}")).Error);
            Assert.AreEqual("No joints of type 'fixed' found on 'GoldenBody'.", JointOps.Remove(P("{\"target\":\"GoldenBody\",\"joint_type\":\"fixed\"}")).Error);
        }

        [Test]
        public void RemoveIsUndoable()
        {
            JointOps.Add(P("{\"target\":\"GoldenBody\",\"joint_type\":\"fixed\"}"));
            UnityEditor.Undo.IncrementCurrentGroup();
            JointOps.Remove(P("{\"target\":\"GoldenBody\",\"joint_type\":\"fixed\"}"));

            UnityEditor.Undo.PerformUndo();

            Assert.IsNotNull(_body.GetComponent<FixedJoint>());
        }
    }
}
