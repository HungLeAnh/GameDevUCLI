using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    public class UcliPrefabToolTests : TempAssetTestBase
    {
        private const string InstancePath = "/UcliTestRoot";
        private string _prefabPath;

        [SetUp]
        public void TurnTheRootIntoAConnectedPrefabInstanceWithAnOverride()
        {
            _prefabPath = TempFolder + "/UcliTestRoot.prefab";
            PrefabUtility.SaveAsPrefabAssetAndConnect(Root, _prefabPath, InteractionMode.AutomatedAction);
            Sample.health = 99;
            PrefabUtility.RecordPrefabInstancePropertyModifications(Sample);
        }

        private static UcliToolResult Call(string action, string path = InstancePath)
            => UcliPrefabOps.Run(new JObject { ["action"] = action, ["path"] = path });

        private static string[] Overrides(string path = InstancePath)
            => ((JObject)Call("overrides", path).Data)["items"].Select(i => (string)i).ToArray();

        private int AssetHealth()
            => AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath).GetComponent<SampleBehaviour>().health;

        [Test]
        public void OverridesListsTheEditedPropertyWithItsNewValue()
        {
            CollectionAssert.Contains(Overrides(), "/UcliTestRoot SampleBehaviour.health = 99");
        }

        [Test]
        public void OverridesOfAChildObjectDescribesTheWholeInstance()
        {
            CollectionAssert.Contains(Overrides("/UcliTestRoot/Hidden"), "/UcliTestRoot SampleBehaviour.health = 99");
        }

        [Test]
        public void OverridesListsAnAddedComponent()
        {
            Root.AddComponent<BoxCollider>();

            CollectionAssert.Contains(Overrides(), "+component /UcliTestRoot BoxCollider");
        }

        [Test]
        public void ApplyWritesTheOverrideIntoThePrefabAssetAndClearsIt()
        {
            Call("apply");

            Assert.AreEqual(99, AssetHealth());
            CollectionAssert.DoesNotContain(Overrides(), "/UcliTestRoot SampleBehaviour.health = 99");
        }

        [Test]
        public void RevertDropsTheOverrideAndLeavesThePrefabAssetAlone()
        {
            Call("revert");

            Assert.AreEqual(10, Root.GetComponent<SampleBehaviour>().health);
            Assert.AreEqual(10, AssetHealth());
        }

        [Test]
        public void AnObjectThatIsNotAPrefabInstanceIsAnError()
        {
            var plain = new GameObject("UcliPlainObject");
            try
            {
                StringAssert.Contains("not part of a prefab instance", Call("overrides", "/UcliPlainObject").Error);
            }
            finally { Object.DestroyImmediate(plain); }
        }

        [Test]
        public void AnUnknownObjectIsAnError()
        {
            StringAssert.Contains("no GameObject", Call("overrides", "/DoesNotExist").Error);
        }
    }
}
