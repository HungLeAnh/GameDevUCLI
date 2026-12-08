using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`prefab info|create|open|save|close|stage`, asserted on the prefab assets, the scene and the prefab stage.</summary>
    public class PrefabStageOpsTests : TempAssetTestBase
    {
        private string _prefabPath;

        [SetUp]
        public void SaveTheRootAsAPrefab()
        {
            _prefabPath = TempFolder + "/Tree.prefab";
            PrefabUtility.SaveAsPrefabAsset(Root, _prefabPath);
        }

        [TearDown]
        public void LeaveThePrefabStage()
        {
            if (PrefabStageUtility.GetCurrentPrefabStage() == null) return;
            PrefabStageUtility.GetCurrentPrefabStage().ClearDirtiness();
            StageUtility.GoToMainStage();
        }

        private static JObject P(string json) => JObject.Parse(json);

        private static JObject Data(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (JObject)result.Data;
        }

        // ---- info ----

        [Test]
        public void InfoDescribesThePrefabAssetWithTheKeysTheGoldenShows()
        {
            var data = Data(PrefabStageOps.Info(P($"{{\"prefabPath\":\"{_prefabPath}\"}}")));

            CollectionAssert.AreEqual(
                new[] { "assetPath", "guid", "prefabType", "rootObjectName", "rootComponentTypes", "childCount", "isVariant", "parentPrefab" },
                data.Properties().Select(p => p.Name));
            Assert.AreEqual(_prefabPath, (string)data["assetPath"]);
            Assert.AreEqual(AssetDatabase.AssetPathToGUID(_prefabPath), (string)data["guid"]);
            Assert.AreEqual("Regular", (string)data["prefabType"]);
            Assert.AreEqual("Tree", (string)data["rootObjectName"]);
            CollectionAssert.AreEqual(new[] { "UnityEngine.Transform", "Ucli.Tests.SampleBehaviour" }, ((JArray)data["rootComponentTypes"]).Select(t => (string)t));
            Assert.AreEqual(1, (int)data["childCount"]);
            Assert.IsFalse((bool)data["isVariant"]);
            Assert.AreEqual(JTokenType.Null, data["parentPrefab"].Type);
        }

        [Test]
        public void InfoOfAVariantNamesItsParentPrefab()
        {
            var variantPath = TempFolder + "/Tree Variant.prefab";
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath));
            PrefabUtility.SaveAsPrefabAsset(instance, variantPath);
            Object.DestroyImmediate(instance);

            var data = Data(PrefabStageOps.Info(P($"{{\"prefabPath\":\"{variantPath}\"}}")));

            Assert.IsTrue((bool)data["isVariant"]);
            Assert.AreEqual(_prefabPath, (string)data["parentPrefab"]);
            Assert.AreEqual("Variant", (string)data["prefabType"]);
        }

        [Test]
        public void InfoRefusesAMissingPathAndAnAssetThatIsNoPrefab()
        {
            StringAssert.Contains("'prefabPath' parameter is required", PrefabStageOps.Info(new JObject()).Error);
            StringAssert.Contains("No prefab asset found", PrefabStageOps.Info(P($"{{\"prefabPath\":\"{TempFolder}/Nope.prefab\"}}")).Error);
        }

        // ---- create ----

        [Test]
        public void CreateSavesASceneObjectAsAPrefabAndLinksTheInstance()
        {
            var thing = new GameObject("Thing");
            thing.AddComponent<BoxCollider>();
            new GameObject("Part").transform.SetParent(thing.transform);
            var path = TempFolder + "/Thing.prefab";

            var data = Data(PrefabStageOps.Create(P($"{{\"target\":\"Thing\",\"prefabPath\":\"{path}\"}}")));

            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            Assert.IsTrue(PrefabUtility.IsPartOfPrefabInstance(thing), "the scene object is now an instance of the new prefab");
            CollectionAssert.AreEqual(
                new[] { "prefabPath", "instanceId", "instanceName", "wasUnlinked", "wasReplaced", "componentCount", "childCount", "materialsPersisted" },
                data.Properties().Select(p => p.Name));
            Assert.AreEqual(path, (string)data["prefabPath"]);
            Assert.AreEqual(ObjectIds.Of(AssetDatabase.LoadAssetAtPath<GameObject>(path)), (int)data["instanceId"], "the id is that of the saved prefab asset root, as the golden shows");
            Assert.AreEqual("Thing", (string)data["instanceName"]);
            Assert.AreEqual(2, (int)data["componentCount"]);
            Assert.AreEqual(1, (int)data["childCount"]);
            Assert.AreEqual(0, (int)data["materialsPersisted"]);
            Assert.IsFalse((bool)data["wasUnlinked"]);
            Assert.IsFalse((bool)data["wasReplaced"]);
            Object.DestroyImmediate(thing);
        }

        [Test]
        public void CreateSelectsTheNewPrefabAssetAsMcpDoes()
        {
            var thing = new GameObject("Thing");
            Selection.activeGameObject = thing;
            var path = TempFolder + "/Selected.prefab";
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Before create");

            Data(PrefabStageOps.Create(P($"{{\"target\":\"Thing\",\"prefabPath\":\"{path}\"}}")));

            Assert.AreSame(AssetDatabase.LoadAssetAtPath<GameObject>(path), Selection.activeGameObject, "editor.selection's golden is taken after prefab create");
            Assert.AreEqual("Before create", Undo.GetCurrentGroupName(), "the selection adds no \"Select ...\" undo group (editor.undo's golden)");
            Selection.activeObject = null;
            Object.DestroyImmediate(thing);
        }

        [Test]
        public void CreateAddsTheExtensionAndTakesAFreeNameForATakenPathUnlessOverwriting()
        {
            var thing = new GameObject("Thing");

            var first = Data(PrefabStageOps.Create(P($"{{\"target\":\"Thing\",\"prefabPath\":\"{TempFolder}/Same\"}}")));
            var second = Data(PrefabStageOps.Create(P($"{{\"target\":\"Thing\",\"prefabPath\":\"{TempFolder}/Same.prefab\",\"unlinkIfInstance\":true}}")));
            var third = Data(PrefabStageOps.Create(P($"{{\"target\":\"Thing\",\"prefabPath\":\"{TempFolder}/Same.prefab\",\"unlinkIfInstance\":true,\"allowOverwrite\":true}}")));

            Assert.AreEqual($"{TempFolder}/Same.prefab", (string)first["prefabPath"]);
            Assert.AreEqual($"{TempFolder}/Same 1.prefab", (string)second["prefabPath"]);
            Assert.IsTrue((bool)second["wasUnlinked"]);
            Assert.AreEqual($"{TempFolder}/Same.prefab", (string)third["prefabPath"]);
            Assert.IsTrue((bool)third["wasReplaced"]);
            Object.DestroyImmediate(thing);
        }

        [Test]
        public void CreateOfAnObjectThatIsAlreadyAnInstanceNeedsUnlinkAndTheErrorSaysWhich()
        {
            var thing = new GameObject("Thing");
            PrefabStageOps.Create(P($"{{\"target\":\"Thing\",\"prefabPath\":\"{TempFolder}/Linked.prefab\"}}"));

            var result = PrefabStageOps.Create(P($"{{\"target\":\"Thing\",\"prefabPath\":\"{TempFolder}/Again.prefab\"}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains($"{TempFolder}/Linked.prefab", result.Error);
            StringAssert.Contains("--unlink", result.Error);
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<GameObject>($"{TempFolder}/Again.prefab"));
            Object.DestroyImmediate(thing);
        }

        [Test]
        public void AnUnlinkedInstanceWhoseSaveFailsIsLinkedToItsPrefabAgain()
        {
            var thing = new GameObject("Thing");
            PrefabStageOps.Create(P($"{{\"target\":\"Thing\",\"prefabPath\":\"{TempFolder}/Linked.prefab\"}}"));
            AssetDatabase.CreateFolder(TempFolder, "Taken.prefab");
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            try
            {
                var result = PrefabStageOps.Create(P($"{{\"target\":\"Thing\",\"prefabPath\":\"{TempFolder}/Taken.prefab\",\"unlinkIfInstance\":true,\"allowOverwrite\":true}}"));

                Assert.IsFalse(result.IsSuccess);
                Assert.IsTrue(PrefabUtility.IsPartOfPrefabInstance(thing), "the scene object lost its prefab link");
                Assert.AreEqual($"{TempFolder}/Linked.prefab", PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(thing));
            }
            finally
            {
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;
                Object.DestroyImmediate(thing);
            }
        }

        [Test]
        public void CreateFindsAnInactiveObjectOnlyWhenAsked()
        {
            var path = $"{TempFolder}/FromHidden.prefab";

            var without = PrefabStageOps.Create(P($"{{\"target\":\"Hidden\",\"prefabPath\":\"{path}\"}}"));
            var with = PrefabStageOps.Create(P($"{{\"target\":\"Hidden\",\"prefabPath\":\"{path}\",\"searchInactive\":true}}"));

            Assert.IsFalse(without.IsSuccess);
            StringAssert.Contains("not found", without.Error);
            Assert.IsTrue(with.IsSuccess, with.Error);
        }

        [Test]
        public void CreateSavesAnInMemoryMaterialAsAnAssetBesideThePrefab()
        {
            var thing = GameObject.CreatePrimitive(PrimitiveType.Cube);
            thing.name = "Painted";
            var renderer = thing.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = new Material(Shader.Find("Sprites/Default")) { name = "Runtime" };

            var data = Data(PrefabStageOps.Create(P($"{{\"target\":\"Painted\",\"prefabPath\":\"{TempFolder}/Painted.prefab\"}}")));

            Assert.AreEqual(1, (int)data["materialsPersisted"]);
            Assert.IsTrue(EditorUtility.IsPersistent(renderer.sharedMaterial));
            StringAssert.StartsWith($"{TempFolder}/Materials/Painted_mat", AssetDatabase.GetAssetPath(renderer.sharedMaterial));
            Object.DestroyImmediate(thing);
        }

        [Test]
        public void CreateRefusesMissingPartsAndPathsOutsideAssets()
        {
            StringAssert.Contains("'target' parameter is required", PrefabStageOps.Create(P("{\"prefabPath\":\"Assets/X.prefab\"}")).Error);
            StringAssert.Contains("'prefabPath' parameter is required", PrefabStageOps.Create(P("{\"target\":\"UcliTestRoot\"}")).Error);
            StringAssert.Contains("within the Assets folder", PrefabStageOps.Create(P("{\"target\":\"UcliTestRoot\",\"prefabPath\":\"Packages/X.prefab\"}")).Error);
            StringAssert.Contains("traversal", PrefabStageOps.Create(P("{\"target\":\"UcliTestRoot\",\"prefabPath\":\"Assets/../X.prefab\"}")).Error);
        }

        // ---- stage ----

        [Test]
        public void StageSaysNoneIsOpenThenDescribesTheOpenOne()
        {
            var closed = PrefabStageOps.Stage(new JObject());
            Assert.IsFalse((bool)closed.Data["isOpen"]);
            CollectionAssert.AreEqual(new[] { "isOpen" }, ((JObject)closed.Data).Properties().Select(p => p.Name));

            Data(PrefabStageOps.Open(P($"{{\"prefabPath\":\"{_prefabPath}\"}}")));
            var open = Data(PrefabStageOps.Stage(new JObject()));

            CollectionAssert.AreEqual(new[] { "isOpen", "assetPath", "prefabRootName", "mode", "isDirty" }, open.Properties().Select(p => p.Name));
            Assert.IsTrue((bool)open["isOpen"]);
            Assert.AreEqual(_prefabPath, (string)open["assetPath"]);
            Assert.AreEqual("Tree", (string)open["prefabRootName"]);
            Assert.AreEqual("InIsolation", (string)open["mode"]);
            Assert.IsFalse((bool)open["isDirty"]);
        }

        [Test]
        public void OpenEntersTheStageAndAnswersWhatItOpened()
        {
            var data = Data(PrefabStageOps.Open(P($"{{\"prefabPath\":\"{_prefabPath}\"}}")));

            CollectionAssert.AreEqual(new[] { "prefabPath", "openedPrefabPath", "rootName", "enteredPrefabStage" }, data.Properties().Select(p => p.Name));
            Assert.AreEqual("Tree", (string)data["rootName"]);
            Assert.IsTrue((bool)data["enteredPrefabStage"]);
            Assert.AreEqual(_prefabPath, PrefabStageUtility.GetCurrentPrefabStage().assetPath);
        }

        [Test]
        public void OpenRefusesWhatIsNoPrefabInAssets()
        {
            StringAssert.Contains("'prefabPath' parameter is required", PrefabStageOps.Open(new JObject()).Error);
            StringAssert.Contains("must end with '.prefab'", PrefabStageOps.Open(P($"{{\"prefabPath\":\"{TempFolder}/Tree.mat\"}}")).Error);
            StringAssert.Contains("Prefab asset not found", PrefabStageOps.Open(P($"{{\"prefabPath\":\"{TempFolder}/Nope.prefab\"}}")).Error);
            StringAssert.Contains("within the Assets folder", PrefabStageOps.Open(P("{\"prefabPath\":\"Packages/x/Y.prefab\"}")).Error);
        }

        // ---- save ----

        [Test]
        public void SaveWritesTheStagesChangesToThePrefabAsset()
        {
            Data(PrefabStageOps.Open(P($"{{\"prefabPath\":\"{_prefabPath}\"}}")));
            PrefabStageUtility.GetCurrentPrefabStage().prefabContentsRoot.GetComponent<SampleBehaviour>().health = 77;

            var data = Data(PrefabStageOps.Save(new JObject()));

            Assert.AreEqual(_prefabPath, (string)data["prefabPath"]);
            Assert.IsTrue((bool)data["saved"]);
            Assert.AreEqual(77, AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath).GetComponent<SampleBehaviour>().health);
            Assert.IsFalse(PrefabStageUtility.GetCurrentPrefabStage().scene.isDirty);
        }

        [Test]
        public void SaveWithNoStageOpenSaysSo()
        {
            var result = PrefabStageOps.Save(new JObject());

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Not currently in prefab editing mode", result.Error);
        }

        // ---- close ----

        [Test]
        public void CloseLeavesTheStageAndNamesThePrefab()
        {
            Data(PrefabStageOps.Open(P($"{{\"prefabPath\":\"{_prefabPath}\"}}")));

            var data = Data(PrefabStageOps.Close(new JObject()));

            Assert.AreEqual(_prefabPath, (string)data["prefabPath"]);
            Assert.IsNull(PrefabStageUtility.GetCurrentPrefabStage());
        }

        [Test]
        public void CloseWithSaveWritesTheChangesFirst()
        {
            Data(PrefabStageOps.Open(P($"{{\"prefabPath\":\"{_prefabPath}\"}}")));
            PrefabStageUtility.GetCurrentPrefabStage().prefabContentsRoot.GetComponent<SampleBehaviour>().health = 31;
            EditorSceneManager.MarkSceneDirty(PrefabStageUtility.GetCurrentPrefabStage().scene);

            Data(PrefabStageOps.Close(P("{\"saveBeforeClose\":true}")));

            Assert.IsNull(PrefabStageUtility.GetCurrentPrefabStage());
            Assert.AreEqual(31, AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath).GetComponent<SampleBehaviour>().health);
        }

        [Test]
        public void CloseWithoutSaveDropsUnsavedChangesInsteadOfAskingTheUser()
        {
            Data(PrefabStageOps.Open(P($"{{\"prefabPath\":\"{_prefabPath}\"}}")));
            PrefabStageUtility.GetCurrentPrefabStage().prefabContentsRoot.GetComponent<SampleBehaviour>().health = 99;
            EditorSceneManager.MarkSceneDirty(PrefabStageUtility.GetCurrentPrefabStage().scene);

            var result = PrefabStageOps.Close(new JObject());

            Assert.IsTrue(result.IsSuccess, result.Error);
            StringAssert.Contains("unsaved changes dropped", result.Message);
            Assert.IsNull(PrefabStageUtility.GetCurrentPrefabStage());
            Assert.AreEqual(10, AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath).GetComponent<SampleBehaviour>().health);
        }

        [Test]
        public void CloseWithNoStageOpenIsNotAnError()
        {
            var result = PrefabStageOps.Close(new JObject());

            Assert.IsTrue(result.IsSuccess);
            Assert.AreEqual("Not currently in prefab editing mode.", result.Message);
        }
    }
}
