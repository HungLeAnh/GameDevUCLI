using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;

namespace Ucli.Tests
{
    /// <summary>`so create|modify` over the SampleSettings fixture asset type.</summary>
    public class ScriptableObjectOpsTests : TempAssetTestBase
    {
        private static JObject P(string json) => JObject.Parse(json);

        private string Make(string name)
        {
            var result = ScriptableObjectOps.Create(P($"{{\"typeName\":\"SampleSettings\",\"folderPath\":\"{TempFolder}\",\"assetName\":\"{name}\"}}"));
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (string)result.Data["path"];
        }

        [Test]
        public void CreateMakesAnAssetOfTheNamedType()
        {
            var result = ScriptableObjectOps.Create(P($"{{\"typeName\":\"SampleSettings\",\"folderPath\":\"{TempFolder}\",\"assetName\":\"Made\"}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual($"{TempFolder}/Made.asset", (string)result.Data["path"]);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SampleSettings>($"{TempFolder}/Made.asset"));
            CollectionAssert.AreEqual(new[] { "guid", "path", "typeNameResolved", "patchResults", "warnings" }, ((JObject)result.Data).Properties().Select(p => p.Name));
        }

        [Test]
        public void CreateWithPatchesAppliesThem()
        {
            var result = ScriptableObjectOps.Create(P($"{{\"typeName\":\"SampleSettings\",\"folderPath\":\"{TempFolder}\",\"assetName\":\"Patched\",\"patches\":[{{\"propertyPath\":\"level\",\"value\":7}}]}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(7, AssetDatabase.LoadAssetAtPath<SampleSettings>($"{TempFolder}/Patched.asset").level);
            Assert.IsTrue((bool)result.Data["patchResults"][0]["ok"]);
        }

        [Test]
        public void CreateRefusesAnUnknownType()
        {
            var unknown = ScriptableObjectOps.Create(P($"{{\"typeName\":\"NoSuchType\",\"folderPath\":\"{TempFolder}\",\"assetName\":\"X\"}}"));

            Assert.IsFalse(unknown.IsSuccess);
            Assert.AreEqual(ScriptableObjectOps.CodeTypeNotFound, unknown.Error);
        }

        [Test]
        public void CreateOfAnExistingNameGetsAUniquePathUnlessOverwriteIsSet()
        {
            Make("Twice");

            var again = ScriptableObjectOps.Create(P($"{{\"typeName\":\"SampleSettings\",\"folderPath\":\"{TempFolder}\",\"assetName\":\"Twice\"}}"));
            var over = ScriptableObjectOps.Create(P($"{{\"typeName\":\"SampleSettings\",\"folderPath\":\"{TempFolder}\",\"assetName\":\"Twice\",\"overwrite\":true}}"));

            Assert.AreEqual($"{TempFolder}/Twice 1.asset", (string)again.Data["path"]);
            Assert.AreEqual($"{TempFolder}/Twice.asset", (string)over.Data["path"]);
        }

        [Test]
        public void ModifySetsAPropertyByItsPath()
        {
            var path = Make("Mod");

            var result = ScriptableObjectOps.Modify(P($"{{\"target\":{{\"path\":\"{path}\"}},\"patches\":[{{\"propertyPath\":\"title\",\"value\":\"hello\"}}]}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("hello", AssetDatabase.LoadAssetAtPath<SampleSettings>(path).title);
            Assert.AreEqual("Set string.", (string)result.Data["results"][0]["message"]);
        }

        [Test]
        public void ADryRunChangesNothing()
        {
            var path = Make("Dry");

            var result = ScriptableObjectOps.Modify(P($"{{\"target\":\"{path}\",\"dryRun\":true,\"patches\":[{{\"propertyPath\":\"level\",\"value\":99}}]}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(1, AssetDatabase.LoadAssetAtPath<SampleSettings>(path).level);
        }

        [Test]
        public void ModifyReportsAPatchForAnUnknownProperty()
        {
            var path = Make("Bad");

            var result = ScriptableObjectOps.Modify(P($"{{\"target\":{{\"path\":\"{path}\"}},\"patches\":[{{\"propertyPath\":\"nope\",\"value\":1}}]}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.IsFalse((bool)result.Data["results"][0]["ok"]);
        }

        [Test]
        public void NormalizeTurnsDotsAndIndexesIntoSerializedPaths()
        {
            Assert.AreEqual("items.Array.data[2].name", SerializedPatcher.Normalize("items[2].name"));
        }
    }
}
