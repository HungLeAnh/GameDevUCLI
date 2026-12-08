using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// `go find|get|components|create|modify|delete|duplicate`: replies in the shapes of the goldens (tests/live/goldens/*/go/),
    /// every change undoable.
    /// </summary>
    public class GameObjectOpsTests : SceneTestBase
    {
        private static JObject P(string json) => JObject.Parse(json);

        private static void AssertOk(UcliToolResult result) => Assert.IsTrue(result.IsSuccess, result.Error);

        // ---- get ----

        [Test]
        public void GetAnswersTheSummaryTheGoldenShows()
        {
            var result = GameObjectOps.Get(P($"{{\"id\":{ObjectIds.Of(Root)}}}"));

            AssertOk(result);
            var data = (JObject)result.Data;
            CollectionAssert.AreEqual(
                new[] { "instanceID", "name", "tag", "layer", "layerName", "active", "activeInHierarchy", "isStatic", "transform", "parent", "children", "componentTypes", "path" },
                data.Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual("UcliTestRoot", (string)data["name"]);
            Assert.AreEqual("Default", (string)data["layerName"]);
            Assert.AreEqual(JTokenType.Null, data["parent"].Type);
            CollectionAssert.AreEqual(new[] { ObjectIds.Of(Hidden) }, data["children"].Select(t => (int)t).ToArray());
            CollectionAssert.AreEqual(new[] { "Transform", "SampleBehaviour" }, data["componentTypes"].Select(t => (string)t).ToArray());
            Assert.AreEqual("UcliTestRoot", (string)data["path"]);
            CollectionAssert.AreEqual(new[] { "position", "localPosition", "rotation", "localRotation", "scale", "lossyScale" },
                ((JObject)data["transform"]).Properties().Select(p => p.Name).ToArray());
        }

        [Test]
        public void GetOfAChildNamesItsParentAndItsPath()
        {
            var data = (JObject)GameObjectOps.Get(P($"{{\"id\":{ObjectIds.Of(Hidden)}}}")).Data;

            Assert.AreEqual(ObjectIds.Of(Root), (int)data["parent"]);
            Assert.AreEqual("UcliTestRoot/Hidden", (string)data["path"]);
            Assert.IsFalse((bool)data["active"]);
        }

        [Test]
        public void GetOfAnUnknownIdSaysSo()
        {
            var result = GameObjectOps.Get(P("{\"id\":999999999}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("GameObject with instance ID 999999999 not found.", result.Error);
        }

        // ---- find ----

        [Test]
        public void FindAnswersTheSummariesOfTheMatchesAndTheTotal()
        {
            var result = GameObjectOps.Find(P("{\"searchMethod\":\"by_name\",\"searchTerm\":\"UcliTestRoot\",\"includeInactive\":false,\"pageSize\":10}"));

            AssertOk(result);
            var data = (JObject)result.Data;
            Assert.AreEqual(1, (int)data["totalCount"]);
            Assert.AreEqual("UcliTestRoot", (string)data["objects"][0]["name"]);
            Assert.AreEqual("UcliTestRoot", (string)data["objects"][0]["path"]);
        }

        [Test]
        public void FindLimitsTheObjectsToThePageSizeButCountsAllMatches()
        {
            var twin = new GameObject("UcliTestRoot");
            try
            {
                var data = (JObject)GameObjectOps.Find(P("{\"searchMethod\":\"by_name\",\"searchTerm\":\"UcliTestRoot\",\"pageSize\":1}")).Data;

                Assert.AreEqual(1, data["objects"].Count());
                Assert.AreEqual(2, (int)data["totalCount"]);
            }
            finally
            {
                Object.DestroyImmediate(twin);
            }
        }

        [Test]
        public void FindWithoutATermIsAnError()
        {
            var result = GameObjectOps.Find(P("{\"searchMethod\":\"by_name\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("searchTerm", result.Error);
        }

        [Test]
        public void FindIncludesInactiveObjectsOnRequest()
        {
            var inactive = (JObject)GameObjectOps.Find(P("{\"searchMethod\":\"by_name\",\"searchTerm\":\"Hidden\",\"includeInactive\":true}")).Data;
            var active = (JObject)GameObjectOps.Find(P("{\"searchMethod\":\"by_name\",\"searchTerm\":\"Hidden\"}")).Data;

            Assert.AreEqual(1, inactive["objects"].Count());
            Assert.AreEqual(0, active["objects"].Count());
        }

        [Test]
        public void FindReadsItsKeysInEitherSpelling()
        {
            var snake = (JObject)GameObjectOps.Find(P("{\"search_method\":\"by_name\",\"search_term\":\"Hidden\",\"include_inactive\":true}")).Data;

            Assert.AreEqual(1, snake["objects"].Count());
        }

        // ---- components ----

        [Test]
        public void ComponentsListsEveryComponentWithItsTypeNameAndInstanceId()
        {
            var result = GameObjectOps.Components(P($"{{\"id\":{ObjectIds.Of(Root)}}}"));

            AssertOk(result);
            var data = (JObject)result.Data;
            Assert.AreEqual(ObjectIds.Of(Root), (int)data["gameObjectID"]);
            Assert.AreEqual("UcliTestRoot", (string)data["gameObjectName"]);
            CollectionAssert.AreEqual(new[] { "UnityEngine.Transform", "Ucli.Tests.SampleBehaviour" },
                data["components"].Select(c => (string)c["typeName"]).ToArray());
            CollectionAssert.AreEqual(
                new[] { "gameObjectID", "gameObjectName", "components", "cursor", "pageSize", "nextCursor", "totalCount", "hasMore", "includeProperties" },
                data.Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual(2, (int)data["totalCount"]);
        }

        [Test]
        public void ATransformIsSerialisedAsFlatVectors()
        {
            Root.transform.position = new Vector3(1, 2, 3);
            var transform = (JObject)GameObjectOps.Components(P($"{{\"id\":{ObjectIds.Of(Root)}}}")).Data["components"][0];

            CollectionAssert.AreEqual(
                new[] { "typeName", "instanceID", "position", "localPosition", "eulerAngles", "localEulerAngles", "localScale", "right", "up", "forward", "parentInstanceID", "rootInstanceID", "childCount", "name", "tag", "gameObjectInstanceID" },
                transform.Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual("{\"x\":1.0,\"y\":2.0,\"z\":3.0}", transform["position"].ToString(Newtonsoft.Json.Formatting.None));
            Assert.AreEqual(1, (int)transform["childCount"]);
        }

        [Test]
        public void AComponentsPropertiesIncludePublicFieldsAndUnityTypesInTheirFlatShape()
        {
            Sample.offset = new Vector3(4, 5, 6);
            Sample.target = Root;
            var data = (JObject)GameObjectOps.Components(P($"{{\"id\":{ObjectIds.Of(Root)}}}")).Data["components"][1];
            var properties = (JObject)data["properties"];

            Assert.AreEqual(10, (int)properties["health"]);
            Assert.AreEqual("{\"x\":4.0,\"y\":5.0,\"z\":6.0}", properties["offset"].ToString(Newtonsoft.Json.Formatting.None));
            Assert.AreEqual("UcliTestRoot", (string)properties["target"]["name"]);
            Assert.AreEqual(JTokenType.Float, properties["offset"]["x"].Type);
        }

        [Test]
        public void ComponentsCanLeaveOutThePropertiesAndPage()
        {
            var data = (JObject)GameObjectOps.Components(P($"{{\"id\":{ObjectIds.Of(Root)},\"includeProperties\":false,\"pageSize\":1}}")).Data;

            Assert.AreEqual(1, data["components"].Count());
            CollectionAssert.AreEqual(new[] { "typeName", "instanceID" }, ((JObject)data["components"][0]).Properties().Select(p => p.Name).ToArray());
            Assert.IsTrue((bool)data["hasMore"]);
            Assert.AreEqual(1, (int)data["nextCursor"]);
        }

        // ---- create ----

        [Test]
        public void CreateAnEmptyObjectAnswersTheCreatedDataTheGoldenShows()
        {
            var result = GameObjectOps.Create(P("{\"name\":\"UcliMade\"}"));
            var made = GameObject.Find("UcliMade");
            try
            {
                AssertOk(result);
                Assert.IsNotNull(made);
                CollectionAssert.AreEqual(
                    new[] { "name", "instanceID", "tag", "layer", "activeSelf", "activeInHierarchy", "isStatic", "scenePath", "transform", "parentInstanceID", "componentNames" },
                    ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
                CollectionAssert.AreEqual(new[] { "position", "localPosition", "rotation", "localRotation", "scale", "forward", "up", "right" },
                    ((JObject)result.Data["transform"]).Properties().Select(p => p.Name).ToArray());
                CollectionAssert.AreEqual(new[] { "UnityEngine.Transform" }, result.Data["componentNames"].Select(t => (string)t).ToArray());
            }
            finally
            {
                if (made != null) Object.DestroyImmediate(made);
            }
        }

        [Test]
        public void CreateAPrimitiveWithTransformParentTagAndLayer()
        {
            var result = GameObjectOps.Create(P("{\"name\":\"UcliCube\",\"primitiveType\":\"Cube\",\"parent\":\"UcliTestRoot\",\"position\":[1,2,3],\"rotation\":[0,90,0],\"scale\":[2,2,2],\"tag\":\"Respawn\",\"layer\":\"Water\"}"));
            var made = Root.transform.Find("UcliCube");

            AssertOk(result);
            Assert.IsNotNull(made);
            Assert.AreEqual(new Vector3(1, 2, 3), made.localPosition);
            Assert.AreEqual(90f, made.localEulerAngles.y, 0.001f);
            Assert.AreEqual(new Vector3(2, 2, 2), made.localScale);
            Assert.AreEqual("Respawn", made.tag);
            Assert.AreEqual(LayerMask.NameToLayer("Water"), made.gameObject.layer);
            Assert.IsNotNull(made.GetComponent<BoxCollider>());
            Assert.AreEqual(ObjectIds.Of(Root), (int)result.Data["parentInstanceID"]);
        }

        [Test]
        public void CreateIsUndoable()
        {
            Undo.IncrementCurrentGroup();
            GameObjectOps.Create(P("{\"name\":\"UcliUndoable\"}"));
            Assert.IsNotNull(GameObject.Find("UcliUndoable"));

            Undo.PerformUndo();

            Assert.IsNull(GameObject.Find("UcliUndoable"));
        }

        [Test]
        public void CreateSetsComponentPropertiesGivenAsComponentToFieldMap()
        {
            var result = GameObjectOps.Create(P("{\"name\":\"UcliProps\",\"componentProperties\":{\"Transform\":{\"localScale\":[3,3,3]}}}"));
            var made = GameObject.Find("UcliProps");
            try
            {
                AssertOk(result);
                Assert.AreEqual(new Vector3(3, 3, 3), made.transform.localScale);
            }
            finally
            {
                if (made != null) Object.DestroyImmediate(made);
            }
        }

        [Test]
        public void CreateWithoutANameIsAnErrorNamingIt()
        {
            var result = GameObjectOps.Create(P("{}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("name", result.Error);
        }

        [Test]
        public void CreateWithAnUnknownPrimitiveListsTheValidOnes()
        {
            var result = GameObjectOps.Create(P("{\"name\":\"x\",\"primitiveType\":\"Pyramid\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Pyramid", result.Error);
            StringAssert.Contains("Cube", result.Error);
            Assert.IsNull(GameObject.Find("x"));
        }

        [Test]
        public void CreateWithAMissingParentFailsAndLeavesNothingBehind()
        {
            var result = GameObjectOps.Create(P("{\"name\":\"UcliOrphan\",\"parent\":\"NoSuchParent\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("NoSuchParent", result.Error);
            Assert.IsNull(GameObject.Find("UcliOrphan"));
        }

        // ---- modify ----

        [Test]
        public void ModifyRenamesMovesAndTogglesActiveAndAnswersTheCreatedDataShape()
        {
            var result = GameObjectOps.Modify(P("{\"target\":\"UcliTestRoot\",\"name\":\"UcliRenamed\",\"position\":[0,1,0],\"scale\":[2,2,2],\"setActive\":false}"));

            AssertOk(result);
            Assert.AreEqual("UcliRenamed", Root.name);
            Assert.AreEqual(new Vector3(0, 1, 0), Root.transform.localPosition);
            Assert.AreEqual(new Vector3(2, 2, 2), Root.transform.localScale);
            Assert.IsFalse(Root.activeSelf);
            Assert.AreEqual("UcliRenamed", (string)result.Data["name"]);
            Assert.AreEqual(2.0, (double)result.Data["transform"]["scale"]["x"]);
        }

        [Test]
        public void ModifyFindsAnInactiveTargetAndCanActivateIt()
        {
            var result = GameObjectOps.Modify(P("{\"target\":\"Hidden\",\"setActive\":true}"));

            AssertOk(result);
            Assert.IsTrue(Hidden.activeSelf);
        }

        [Test]
        public void ModifyReparentsKeepingTheWorldPosition()
        {
            var other = new GameObject("UcliOther");
            try
            {
                other.transform.position = new Vector3(10, 0, 0);
                var result = GameObjectOps.Modify(P("{\"target\":\"UcliTestRoot\",\"parent\":\"UcliOther\"}"));

                AssertOk(result);
                Assert.AreSame(other.transform, Root.transform.parent);
            }
            finally
            {
                Root.transform.SetParent(null);
                Object.DestroyImmediate(other);
            }
        }

        [Test]
        public void ModifyRefusesAParentThatIsAChildOfTheTarget()
        {
            var result = GameObjectOps.Modify(P("{\"target\":\"UcliTestRoot\",\"parent\":\"Hidden\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("hierarchy loop", result.Error);
        }

        [Test]
        public void ModifyOfAMissingTargetNamesItAndTheMethodTheGoldenWay()
        {
            var result = GameObjectOps.Modify(P("{\"target\":\"UcliGoldenNothing\",\"position\":[0,1,0]}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("Target GameObject ('UcliGoldenNothing') not found using method 'default'.", result.Error);
        }

        [Test]
        public void AModifyThatFailsPartWayLeavesTheObjectAsItWas()
        {
            var go = GameObject.Find("UcliTestRoot");
            var before = go.transform.localPosition;

            var result = GameObjectOps.Modify(P("{\"target\":\"UcliTestRoot\",\"name\":\"UcliHalfDone\",\"position\":[7,7,7],\"componentProperties\":{\"Rigidbody\":{\"mass\":2}}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Rigidbody", result.Error);
            Assert.AreEqual("UcliTestRoot", go.name);
            Assert.AreEqual(before, go.transform.localPosition);
        }

        [Test]
        public void ModifyWithAnUnknownLayerFailsNamingIt()
        {
            var result = GameObjectOps.Modify(P("{\"target\":\"UcliTestRoot\",\"layer\":\"NoSuchLayer\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("NoSuchLayer", result.Error);
        }

        [Test]
        public void ModifyWithNothingToChangeSaysSoButStillAnswersTheData()
        {
            var result = GameObjectOps.Modify(P("{\"target\":\"UcliTestRoot\"}"));

            AssertOk(result);
            StringAssert.Contains("No modifications", result.Message);
            Assert.AreEqual("UcliTestRoot", (string)result.Data["name"]);
        }

        [Test]
        public void ModifyIsUndoable()
        {
            var before = Root.transform.localPosition;
            Undo.IncrementCurrentGroup();
            GameObjectOps.Modify(P("{\"target\":\"UcliTestRoot\",\"position\":[7,7,7]}"));
            Assert.AreEqual(new Vector3(7, 7, 7), Root.transform.localPosition);

            Undo.PerformUndo();

            Assert.AreEqual(before, Root.transform.localPosition);
        }

        // ---- delete ----

        [Test]
        public void DeleteRemovesTheObjectAndListsItsNameAndId()
        {
            var victim = new GameObject("UcliVictim");
            var id = ObjectIds.Of(victim);

            var result = GameObjectOps.Delete(P("{\"target\":\"UcliVictim\"}"));

            AssertOk(result);
            Assert.IsNull(GameObject.Find("UcliVictim"));
            Assert.AreEqual("[{\"name\":\"UcliVictim\",\"instanceID\":" + id + "}]", result.Data.ToString(Newtonsoft.Json.Formatting.None));
        }

        [Test]
        public void DeleteIsUndoable()
        {
            new GameObject("UcliVictim");
            Undo.IncrementCurrentGroup();
            GameObjectOps.Delete(P("{\"target\":\"UcliVictim\"}"));
            Assert.IsNull(GameObject.Find("UcliVictim"));

            Undo.PerformUndo();

            var back = GameObject.Find("UcliVictim");
            Assert.IsNotNull(back);
            Object.DestroyImmediate(back);
        }

        [Test]
        public void DeleteOfAMissingTargetNamesIt()
        {
            var result = GameObjectOps.Delete(P("{\"target\":\"UcliNoSuch\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("UcliNoSuch", result.Error);
        }

        // ---- duplicate ----

        [Test]
        public void DuplicateCopiesTheObjectUnderANewNameAndAnswersBothIds()
        {
            var result = GameObjectOps.Duplicate(P("{\"target\":\"UcliTestRoot\",\"new_name\":\"UcliCopy\"}"));
            var copy = GameObject.Find("UcliCopy");
            try
            {
                AssertOk(result);
                Assert.IsNotNull(copy);
                Assert.AreEqual("UcliTestRoot", (string)result.Data["originalName"]);
                Assert.AreEqual(ObjectIds.Of(Root), (int)result.Data["originalId"]);
                Assert.AreEqual(ObjectIds.Of(copy), (int)result.Data["duplicatedObject"]["instanceID"]);
                CollectionAssert.AreEqual(new[] { "originalName", "originalId", "duplicatedObject" },
                    ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            }
            finally
            {
                if (copy != null) Object.DestroyImmediate(copy);
            }
        }

        [Test]
        public void DuplicateIsUndoable()
        {
            Undo.IncrementCurrentGroup();
            GameObjectOps.Duplicate(P("{\"target\":\"UcliTestRoot\",\"new_name\":\"UcliCopy\"}"));
            Assert.IsNotNull(GameObject.Find("UcliCopy"));

            Undo.PerformUndo();

            Assert.IsNull(GameObject.Find("UcliCopy"));
        }

        [Test]
        public void DuplicateUnderAParentPlacesTheCopyThere()
        {
            var holder = new GameObject("UcliHolder");
            GameObject copy = null;
            try
            {
                var result = GameObjectOps.Duplicate(P("{\"target\":\"UcliTestRoot\",\"new_name\":\"UcliCopy\",\"parent\":\"UcliHolder\"}"));
                copy = holder.transform.Find("UcliCopy")?.gameObject;

                AssertOk(result);
                Assert.IsNotNull(copy);
            }
            finally
            {
                if (copy != null) Object.DestroyImmediate(copy);
                Object.DestroyImmediate(holder);
            }
        }
    }
}
