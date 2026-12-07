using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`prefab hierarchy`: every object inside a prefab asset, read without opening the prefab stage.</summary>
    public class PrefabHierarchyOpsTests : TempAssetTestBase
    {
        private string _prefabPath;

        [SetUp]
        public void SaveTheRootAsAPrefab()
        {
            _prefabPath = TempFolder + "/Tree.prefab";
            PrefabUtility.SaveAsPrefabAsset(Root, _prefabPath);
        }

        private static JObject Data(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (JObject)result.Data;
        }

        [Test]
        public void ListsTheRootThenItsChildrenDepthFirstWithPaths()
        {
            var data = Data(PrefabHierarchyOps.Run(new JObject { ["prefabPath"] = _prefabPath }));

            Assert.AreEqual(_prefabPath, (string)data["prefabPath"]);
            Assert.AreEqual(2, (int)data["total"]);
            var items = ((JArray)data["items"]).Cast<JObject>().ToArray();
            CollectionAssert.AreEqual(new[] { "Tree", "Tree/Hidden" }, items.Select(i => (string)i["path"]));
            CollectionAssert.AreEqual(
                new[] { "name", "instanceId", "path", "activeSelf", "childCount", "componentTypes", "prefab" },
                items[0].Properties().Select(p => p.Name));
            Assert.AreEqual(1, (int)items[0]["childCount"]);
            Assert.IsFalse((bool)items[1]["activeSelf"]);
            CollectionAssert.AreEqual(new[] { "UnityEngine.Transform", "Ucli.Tests.SampleBehaviour" }, ((JArray)items[0]["componentTypes"]).Select(t => (string)t));
        }

        [Test]
        public void TheRootCarriesItsPrefabFlagsAndTheAssetPath()
        {
            var data = Data(PrefabHierarchyOps.Run(new JObject { ["prefabPath"] = _prefabPath }));

            var prefab = (JObject)data["items"][0]["prefab"];
            CollectionAssert.AreEqual(new[] { "isRoot", "isNestedRoot", "nestingDepth", "assetPath", "parentPath" }, prefab.Properties().Select(p => p.Name));
            Assert.IsTrue((bool)prefab["isRoot"]);
            Assert.IsFalse((bool)prefab["isNestedRoot"]);
            Assert.AreEqual(0, (int)prefab["nestingDepth"]);
            Assert.AreEqual(_prefabPath, (string)prefab["assetPath"]);
            Assert.AreEqual(JTokenType.Null, prefab["parentPath"].Type);
        }

        [Test]
        public void ANestedPrefabInstanceIsMarkedWithItsOwnAssetAndDepth()
        {
            var innerPath = TempFolder + "/Inner.prefab";
            var inner = new GameObject("Inner");
            PrefabUtility.SaveAsPrefabAsset(inner, innerPath);
            Object.DestroyImmediate(inner);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(innerPath));
            instance.transform.SetParent(Root.transform);
            PrefabUtility.SaveAsPrefabAsset(Root, _prefabPath);

            var items = ((JArray)Data(PrefabHierarchyOps.Run(new JObject { ["prefabPath"] = _prefabPath }))["items"]).Cast<JObject>().ToArray();

            var nested = items.Single(i => (string)i["name"] == "Inner")["prefab"];
            Assert.IsTrue((bool)nested["isNestedRoot"]);
            Assert.AreEqual(1, (int)nested["nestingDepth"]);
            Assert.AreEqual(innerPath, (string)nested["assetPath"]);
            Assert.AreEqual(_prefabPath, (string)nested["parentPath"]);
        }

        [Test]
        public void TheEditorScenesAreLeftAsTheyWere()
        {
            var before = UnityEngine.SceneManagement.SceneManager.sceneCount;

            PrefabHierarchyOps.Run(new JObject { ["prefabPath"] = _prefabPath });

            Assert.AreEqual(before, UnityEngine.SceneManagement.SceneManager.sceneCount);
        }

        [Test]
        public void AMissingPathAnInvalidPathAndAMissingAssetAreNamed()
        {
            StringAssert.Contains("'prefabPath'", PrefabHierarchyOps.Run(new JObject()).Error);
            StringAssert.Contains("Invalid prefab path", PrefabHierarchyOps.Run(new JObject { ["prefabPath"] = "Assets/../x.prefab" }).Error);
            StringAssert.Contains("Failed to load prefab contents from 'Assets/Nope.prefab'", PrefabHierarchyOps.Run(new JObject { ["prefabPath"] = "Assets/Nope.prefab" }).Error);
        }
    }
}
