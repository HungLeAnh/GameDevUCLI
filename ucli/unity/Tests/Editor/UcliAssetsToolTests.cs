using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    public class UcliAssetsToolTests : TempAssetTestBase
    {
        private string _materialPath;
        private string _prefabPath;

        [SetUp]
        public void CreateMaterialAndPrefabUsingIt()
        {
            _materialPath = TempFolder + "/Used.mat";
            AssetDatabase.CreateAsset(new Material(Shader.Find("Sprites/Default")), _materialPath);
            var holder = GameObject.CreatePrimitive(PrimitiveType.Quad);
            holder.GetComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(_materialPath);
            _prefabPath = TempFolder + "/User.prefab";
            PrefabUtility.SaveAsPrefabAsset(holder, _prefabPath);
            Object.DestroyImmediate(holder);
        }

        private static string[] Items(string action, string path, params (string key, JToken value)[] extra)
        {
            var request = new JObject { ["action"] = action, ["path"] = path };
            foreach (var (key, value) in extra) request[key] = value;
            var data = (JObject)UcliAssetsOps.Run(request).Data;
            return data["items"].Select(i => (string)i).ToArray();
        }

        [Test]
        public void DepsListsTheAssetsAPrefabUsesWithoutItself()
        {
            var deps = Items("deps", _prefabPath);

            CollectionAssert.Contains(deps, _materialPath);
            CollectionAssert.DoesNotContain(deps, _prefabPath);
        }

        [Test]
        public void RefsListsTheAssetsThatMentionTheTargetsGuid()
        {
            CollectionAssert.Contains(Items("refs", _materialPath), _prefabPath);
        }

        [Test]
        public void RefsHonorsTheInFilterToNarrowTheSearch()
        {
            CollectionAssert.IsEmpty(Items("refs", _materialPath, ("in", "t:Scene")));
            CollectionAssert.Contains(Items("refs", _materialPath, ("in", "t:Scene|t:Prefab")), _prefabPath);
        }

        [Test]
        public void RefsOfAnUnreferencedAssetIsEmpty()
        {
            CollectionAssert.IsEmpty(Items("refs", _prefabPath));
        }

        [Test]
        public void AMissingAssetIsAnError()
        {
            var response = UcliAssetsOps.Run(new JObject { ["action"] = "deps", ["path"] = TempFolder + "/nothing.prefab" });

            StringAssert.Contains("no asset", response.Error);
        }
    }
}
