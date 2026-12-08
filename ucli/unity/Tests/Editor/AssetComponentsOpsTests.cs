using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`asset components`: the components on a prefab asset's root, as `{typeName, instanceID}`.</summary>
    public class AssetComponentsOpsTests : TempAssetTestBase
    {
        private string _prefabPath;

        [SetUp]
        public void SaveTheRootAsAPrefab()
        {
            _prefabPath = TempFolder + "/Components.prefab";
            PrefabUtility.SaveAsPrefabAsset(Root, _prefabPath);
        }

        [Test]
        public void ListsEachComponentWithItsTypeNameAndInstanceId()
        {
            var result = AssetComponentsOps.Run(new JObject { ["path"] = _prefabPath });

            Assert.IsTrue(result.IsSuccess, result.Error);
            var items = ((JArray)result.Data).Cast<JObject>().ToArray();
            CollectionAssert.AreEqual(new[] { "UnityEngine.Transform", "Ucli.Tests.SampleBehaviour" }, items.Select(i => (string)i["typeName"]));
            CollectionAssert.AreEqual(new[] { "typeName", "instanceID" }, items[0].Properties().Select(p => p.Name));
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath);
            Assert.AreEqual(ObjectIds.Of(asset.transform), (int)items[0]["instanceID"]);
            Assert.AreSame(asset.transform, ObjectIds.Resolve((int)items[0]["instanceID"]));
            Assert.AreEqual("Found 2 component(s) on asset '" + _prefabPath + "'.", result.Message);
        }

        [Test]
        public void ANonPrefabAssetIsRefusedWithItsType()
        {
            var material = TempFolder + "/M.mat";
            AssetDatabase.CreateAsset(new Material(Shader.Find("Standard") ?? Shader.Find("Sprites/Default")), material);

            var result = AssetComponentsOps.Run(new JObject { ["path"] = material });

            StringAssert.Contains("is not a GameObject", result.Error);
        }

        [Test]
        public void AMissingAssetAndAMissingPathAreNamed()
        {
            StringAssert.Contains("Asset not found at path: Assets/Nope.prefab", AssetComponentsOps.Run(new JObject { ["path"] = "Assets/Nope.prefab" }).Error);
            StringAssert.Contains("'path'", AssetComponentsOps.Run(new JObject()).Error);
        }

        [Test]
        public void APathThatLeavesTheProjectIsRefused()
        {
            StringAssert.Contains("Invalid asset path", AssetComponentsOps.Run(new JObject { ["path"] = "Assets/../../etc/x.prefab" }).Error);
        }
    }
}
