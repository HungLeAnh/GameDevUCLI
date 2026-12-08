using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`phys simulate-step` and `phys validate`.</summary>
    public class PhysicsSimulateValidateTests : PhysicsTestBase
    {
        [Test]
        public void SimulateStepMovesAFallingBodyAndReportsIt()
        {
            var body = Cube("Faller", new Vector3(0, 5, 0), body: true);

            var result = SimulateOps.Step(P("{\"steps\":1,\"target\":\"Faller\"}"));

            AssertOk(result);
            var data = (JObject)result.Data;
            CollectionAssert.AreEqual(new[] { "steps_executed", "step_size", "dimension", "rigidbodies" }, data.Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual(1, (int)data["steps_executed"]);
            var reported = (JObject)data["rigidbodies"][0];
            CollectionAssert.AreEqual(new[] { "name", "instanceID", "position", "velocity", "angularVelocity" }, reported.Properties().Select(p => p.Name).ToArray());
            Assert.Less((float)reported["position"][1], 5f);
            Assert.AreEqual(body.GetComponent<Rigidbody>().position.y, (float)reported["position"][1], 1e-5f);
        }

        [Test]
        public void SimulateStepWithoutATargetListsTheMovingBodies()
        {
            Cube("Faller", new Vector3(0, 5, 0), body: true);

            var result = SimulateOps.Step(P("{}"));

            AssertOk(result);
            Assert.AreEqual(Time.fixedDeltaTime, (float)result.Data["step_size"], 1e-6f);
            CollectionAssert.Contains(result.Data["rigidbodies"].Select(r => (string)r["name"]).ToArray(), "Faller");
        }

        [Test]
        public void SimulateStepLeavesTheSimulationModeAsItWas()
        {
            var before = Physics.simulationMode;

            SimulateOps.Step(P("{\"steps\":2}"));

            Assert.AreEqual(before, Physics.simulationMode);
        }

        [Test]
        public void SimulateStepDoesNotLeaveTheDynamicsSettingsDirty()
        {
            var settings = UnityEditor.AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/DynamicsManager.asset")[0];
            if (UnityEditor.EditorUtility.IsDirty(settings)) Assert.Ignore("DynamicsManager.asset has unsaved changes in this Editor");

            SimulateOps.Step(P("{\"steps\":1}"));

            Assert.IsFalse(UnityEditor.EditorUtility.IsDirty(settings), "a later save would re-serialise DynamicsManager.asset");
        }

        [Test]
        public void A2DStepRunsInScriptModeAndLeavesThe2DSettingsAsTheyWere()
        {
            var settings = UnityEditor.AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/Physics2DSettings.asset")[0];
            if (UnityEditor.EditorUtility.IsDirty(settings)) Assert.Ignore("Physics2DSettings.asset has unsaved changes in this Editor");
            var before = Physics2D.simulationMode;
            var go = new GameObject("Faller2D");
            go.transform.position = new Vector3(0, 5, 0);
            go.AddComponent<Rigidbody2D>();
            try
            {
                var result = SimulateOps.Step(P("{\"dimension\":\"2d\",\"steps\":2,\"target\":\"Faller2D\"}"));

                AssertOk(result);
                Assert.Less((float)result.Data["rigidbodies"][0]["position"][1], 5f);
                Assert.AreEqual(before, Physics2D.simulationMode);
                Assert.IsFalse(UnityEditor.EditorUtility.IsDirty(settings), "a later save would re-serialise Physics2DSettings.asset");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void SimulateStepKeepsTheStepCountBetweenOneAndAHundred()
        {
            Assert.AreEqual(100, (int)SimulateOps.Step(P("{\"steps\":5000}")).Data["steps_executed"]);
            Assert.AreEqual(1, (int)SimulateOps.Step(P("{\"steps\":0}")).Data["steps_executed"]);
        }

        [Test]
        public void SimulateStepRefusesAnUnknownDimension()
        {
            Assert.AreEqual("Invalid dimension: 'x'. Use '3d' or '2d'.", SimulateOps.Step(P("{\"dimension\":\"x\"}")).Error);
        }

        [Test]
        public void ValidateAnAllClearTargetAnswersTheGoldenShape()
        {
            var body = Cube("GoldenBody", new Vector3(0, 5, 0), body: true);
#if UNITY_6000_0_OR_NEWER
            body.GetComponent<BoxCollider>().sharedMaterial = new PhysicsMaterial();
#else
            body.GetComponent<BoxCollider>().sharedMaterial = new PhysicMaterial();
#endif

            var result = ValidateOps.Run(P("{\"target\":\"GoldenBody\"}"));

            AssertOk(result);
            CollectionAssert.AreEqual(new[] { "warnings", "warning_count", "objects_scanned", "page_size", "cursor", "next_cursor", "summary" },
                ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual(1, (int)result.Data["objects_scanned"]);
            CollectionAssert.AreEqual(new[] { "non_convex_mesh", "missing_rigidbody", "non_uniform_scale", "fast_object_discrete", "missing_physics_material", "collision_matrix", "mixed_2d_3d" },
                ((JObject)result.Data["summary"]).Properties().Select(p => p.Name).ToArray());
        }

        [Test]
        public void ValidateFlagsAFastBodyWithDiscreteDetectionAndAMissingMaterial()
        {
            Cube("BulletOne", Vector3.zero, body: true);

            var result = ValidateOps.Run(P("{\"target\":\"BulletOne\",\"dimension\":\"3d\"}"));

            AssertOk(result);
            Assert.AreEqual(1, (int)result.Data["summary"]["fast_object_discrete"]);
            Assert.AreEqual(1, (int)result.Data["summary"]["missing_physics_material"]);
            Assert.IsTrue(result.Data["warnings"].Any(w => ((string)w).StartsWith("'BulletOne' uses Discrete collision detection")));
        }

        [Test]
        public void ValidateFlagsANonConvexMeshColliderOnADynamicBody()
        {
            var go = Cube("Mesh", Vector3.zero, body: true);
            Object.DestroyImmediate(go.GetComponent<BoxCollider>());
            go.AddComponent<MeshCollider>().convex = false;

            var result = ValidateOps.Run(P("{\"target\":\"Mesh\"}"));

            Assert.AreEqual(1, (int)result.Data["summary"]["non_convex_mesh"]);
        }

        [Test]
        public void ValidateFlagsNonUniformScale()
        {
            var go = Cube("Squashed", Vector3.zero);
            go.transform.localScale = new Vector3(1, 3, 1);

            var result = ValidateOps.Run(P("{\"target\":\"Squashed\"}"));

            Assert.AreEqual(1, (int)result.Data["summary"]["non_uniform_scale"]);
        }

        [Test]
        public void ValidatePagesItsWarnings()
        {
            for (var i = 0; i < 3; i++) Cube("Loose" + i, new Vector3(i * 3, 0, 0));

            var first = ValidateOps.Run(P("{\"page_size\":2}"));
            var second = ValidateOps.Run(P("{\"page_size\":2,\"cursor\":2}"));

            Assert.AreEqual(2, ((JArray)first.Data["warnings"]).Count);
            Assert.AreEqual(2, (int)first.Data["next_cursor"]);
            Assert.AreEqual(2, (int)second.Data["cursor"]);
            Assert.GreaterOrEqual((int)first.Data["warning_count"], 3);
        }

        [Test]
        public void ValidateNamesATargetThatIsNotThere()
        {
            Assert.AreEqual("Target GameObject 'Nobody' not found.", ValidateOps.Run(P("{\"target\":\"Nobody\"}")).Error);
        }
    }
}
