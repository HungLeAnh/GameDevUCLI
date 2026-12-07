using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`comp add|remove|set`: the replies of the goldens (tests/live/goldens/*/comp/), every change undoable.</summary>
    public class ComponentOpsTests : SceneTestBase
    {
        private static JObject P(string json) => JObject.Parse(json);

        private static void AssertOk(UcliToolResult result) => Assert.IsTrue(result.IsSuccess, result.Error);

        // ---- add ----

        [Test]
        public void AddPutsTheComponentOnTheTargetAndAnswersItsTypeAndIds()
        {
            var result = ComponentOps.Add(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"BoxCollider\"}"));

            AssertOk(result);
            var box = Root.GetComponent<BoxCollider>();
            Assert.IsNotNull(box);
            CollectionAssert.AreEqual(new[] { "instanceID", "componentType", "componentInstanceID" },
                ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual(ObjectIds.Of(Root), (int)result.Data["instanceID"]);
            Assert.AreEqual("UnityEngine.BoxCollider", (string)result.Data["componentType"]);
            Assert.AreEqual(ObjectIds.Of(box), (int)result.Data["componentInstanceID"]);
        }

        [Test]
        public void AddAcceptsAnInstanceIdAsTheTarget()
        {
            var result = ComponentOps.Add(P($"{{\"target\":\"{ObjectIds.Of(Root)}\",\"componentType\":\"SphereCollider\"}}"));

            AssertOk(result);
            Assert.IsNotNull(Root.GetComponent<SphereCollider>());
        }

        [Test]
        public void AddCanSetFieldsInTheSameCall()
        {
            var result = ComponentOps.Add(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"Light\",\"properties\":{\"intensity\":3.5,\"type\":\"Directional\"}}"));

            AssertOk(result);
            var light = Root.GetComponent<Light>();
            Assert.AreEqual(3.5f, light.intensity, 0.0001f);
            Assert.AreEqual(LightType.Directional, light.type);
        }

        [Test]
        public void AddOfAnUnknownTypeNamesItAndHintsAtAFullName()
        {
            var result = ComponentOps.Add(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"NoSuchComponentXyz\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("NoSuchComponentXyz", result.Error);
        }

        [Test]
        public void AddOnAMissingTargetNamesTheTarget()
        {
            var result = ComponentOps.Add(P("{\"target\":\"UcliNoSuchObject\",\"componentType\":\"BoxCollider\"}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("Target GameObject ('UcliNoSuchObject') not found using method 'default'.", result.Error);
        }

        [Test]
        public void AddWithoutATypeNamesTheMissingKey()
        {
            var result = ComponentOps.Add(P("{\"target\":\"UcliTestRoot\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("componentType", result.Error);
        }

        [Test]
        public void AddIsUndoable()
        {
            Undo.IncrementCurrentGroup();
            ComponentOps.Add(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"BoxCollider\"}"));
            Assert.IsNotNull(Root.GetComponent<BoxCollider>());

            Undo.PerformUndo();

            Assert.IsNull(Root.GetComponent<BoxCollider>());
        }

        // ---- remove ----

        [Test]
        public void RemoveTakesTheComponentOffAndAnswersTheObjectId()
        {
            Root.AddComponent<BoxCollider>();

            var result = ComponentOps.Remove(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"BoxCollider\"}"));

            AssertOk(result);
            Assert.IsNull(Root.GetComponent<BoxCollider>());
            Assert.AreEqual("{\"instanceID\":" + ObjectIds.Of(Root) + "}", result.Data.ToString(Newtonsoft.Json.Formatting.None));
        }

        [Test]
        public void RemoveOfAComponentTheObjectLacksNamesBothTheGoldenWay()
        {
            var result = ComponentOps.Remove(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"CapsuleCollider\"}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("Component 'CapsuleCollider' not found on 'UcliTestRoot'.", result.Error);
        }

        [Test]
        public void RemoveByIndexTakesOffThatOneOfSeveral()
        {
            Root.AddComponent<BoxCollider>();
            Root.AddComponent<BoxCollider>();

            var result = ComponentOps.Remove(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"BoxCollider\",\"componentIndex\":1}"));

            AssertOk(result);
            Assert.AreEqual(1, Root.GetComponents<BoxCollider>().Length);
            Assert.AreEqual(1, (int)result.Data["componentIndex"]);
        }

        [Test]
        public void RemoveByAnIndexOutOfRangeSaysHowManyThereAre()
        {
            Root.AddComponent<BoxCollider>();

            var result = ComponentOps.Remove(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"BoxCollider\",\"componentIndex\":5}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("out of range", result.Error);
            StringAssert.Contains("1", result.Error);
        }

        [Test]
        public void ATransformCannotBeRemoved()
        {
            var result = ComponentOps.Remove(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"Transform\"}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.IsNotNull(Root.transform);
        }

        [Test]
        public void RemoveIsUndoable()
        {
            Root.AddComponent<BoxCollider>();
            Undo.IncrementCurrentGroup();
            ComponentOps.Remove(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"BoxCollider\"}"));
            Assert.IsNull(Root.GetComponent<BoxCollider>());

            Undo.PerformUndo();

            Assert.IsNotNull(Root.GetComponent<BoxCollider>());
        }

        // ---- set ----

        [Test]
        public void SetWritesFieldsAndPropertiesAndAnswersTheObjectId()
        {
            var light = Root.AddComponent<Light>();

            var result = ComponentOps.Set(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"Light\",\"properties\":{\"intensity\":2}}"));

            AssertOk(result);
            Assert.AreEqual(2f, light.intensity, 0.0001f);
            Assert.AreEqual("{\"instanceID\":" + ObjectIds.Of(Root) + "}", result.Data.ToString(Newtonsoft.Json.Formatting.None));
        }

        [Test]
        public void SetConvertsValuesToTheMembersType()
        {
            var result = ComponentOps.Set(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"SampleBehaviour\",\"properties\":" +
                "{\"health\":\"42\",\"offset\":[1,2,3],\"mode\":\"Running\",\"pinged\":true,\"names\":[\"x\",\"y\",\"z\"]}}"));

            AssertOk(result);
            Assert.AreEqual(42, Sample.health);
            Assert.AreEqual(new Vector3(1, 2, 3), Sample.offset);
            Assert.AreEqual(SampleMode.Running, Sample.mode);
            Assert.IsTrue(Sample.pinged);
            CollectionAssert.AreEqual(new[] { "x", "y", "z" }, Sample.names);
        }

        [Test]
        public void SetReachesIntoANestedObjectWithADottedMap()
        {
            var result = ComponentOps.Set(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"SampleBehaviour\",\"properties\":{\"data\":{\"value\":9}}}"));

            AssertOk(result);
            Assert.AreEqual(9, Sample.data.value);
        }

        [Test]
        public void SetAssignsASceneObjectReferenceFromAnInstanceId()
        {
            var result = ComponentOps.Set(P($"{{\"target\":\"UcliTestRoot\",\"componentType\":\"SampleBehaviour\",\"properties\":{{\"target\":{ObjectIds.Of(Hidden)}}}}}"));

            AssertOk(result);
            Assert.AreSame(Hidden, Sample.target);
        }

        [Test]
        public void SetOfAnUnknownPropertyFailsListingItAndKeepsTheOthers()
        {
            var result = ComponentOps.Set(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"SampleBehaviour\",\"properties\":{\"health\":3,\"noSuchField\":1}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("noSuchField", result.Error);
            StringAssert.Contains("noSuchField", result.Data["errors"][0].ToString());
            Assert.AreEqual(3, Sample.health);
        }

        [Test]
        public void SetOfAComponentTheObjectLacksNamesBoth()
        {
            var result = ComponentOps.Set(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"Light\",\"properties\":{\"intensity\":2}}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("Component 'Light' not found on 'UcliTestRoot'.", result.Error);
        }

        [Test]
        public void SetWithNoPropertiesSaysSo()
        {
            var result = ComponentOps.Set(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"SampleBehaviour\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("properties", result.Error);
        }

        [Test]
        public void SetIsUndoable()
        {
            Undo.IncrementCurrentGroup();
            ComponentOps.Set(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"SampleBehaviour\",\"properties\":{\"health\":99}}"));
            Assert.AreEqual(99, Sample.health);

            Undo.PerformUndo();

            Assert.AreEqual(10, Sample.health);
        }

        [Test]
        public void SetOnTheNthComponentOfATypeHonoursTheIndex()
        {
            var first = Root.GetComponent<SampleBehaviour>();
            var second = Root.AddComponent<SampleBehaviour>();
            first.health = 1;

            ComponentOps.Set(P("{\"target\":\"UcliTestRoot\",\"componentType\":\"SampleBehaviour\",\"componentIndex\":1,\"properties\":{\"health\":5}}"));

            Assert.AreEqual(1, first.health);
            Assert.AreEqual(5, second.health);
        }
    }
}
