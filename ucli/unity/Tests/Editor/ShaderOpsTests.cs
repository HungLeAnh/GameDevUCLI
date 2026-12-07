using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;

namespace Ucli.Tests
{
    /// <summary>`shader create|read|update|delete`.</summary>
    public class ShaderOpsTests : TempAssetTestBase
    {
        private static JObject P(string json) => JObject.Parse(json);

        private static string Name(string suffix) => "UcliShaderTest" + suffix;

        [Test]
        public void CreateWritesTheTemplateWhenNoContentsAreGiven()
        {
            var name = Name("Template");

            var result = ShaderOps.Create(P($"{{\"name\":\"{name}\",\"path\":\"{TempFolder}\"}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual($"{TempFolder}/{name}.shader", (string)result.Data["path"]);
            StringAssert.Contains(name, File.ReadAllText($"{TempFolder}/{name}.shader"));
        }

        [Test]
        public void CreateRefusesAnExistingFileAndABadName()
        {
            var name = Name("Twice");
            ShaderOps.Create(P($"{{\"name\":\"{name}\",\"path\":\"{TempFolder}\"}}"));

            var again = ShaderOps.Create(P($"{{\"name\":\"{name}\",\"path\":\"{TempFolder}\"}}"));
            var bad = ShaderOps.Create(P($"{{\"name\":\"1bad name\",\"path\":\"{TempFolder}\"}}"));

            StringAssert.Contains("already exists", again.Error);
            StringAssert.StartsWith("Invalid shader name", bad.Error);
        }

        [Test]
        public void ReadReturnsTheContentsAndFlagsASmallFileAsNotEncoded()
        {
            var name = Name("Read");
            ShaderOps.Create(P($"{{\"name\":\"{name}\",\"path\":\"{TempFolder}\"}}"));

            var result = ShaderOps.Read(P($"{{\"name\":\"{name}\",\"path\":\"{TempFolder}\"}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.IsFalse((bool)result.Data["contentsEncoded"]);
            Assert.AreEqual(JTokenType.Null, result.Data["encodedContents"].Type);
            StringAssert.Contains(name, (string)result.Data["contents"]);
        }

        [Test]
        public void ALargeFileComesBackBase64EncodedAsWell()
        {
            var name = Name("Large");
            var padding = new string('/', ShaderOps.EncodeAbove + 10);
            ShaderOps.Create(P($"{{\"name\":\"{name}\",\"path\":\"{TempFolder}\",\"contents\":\"Shader \\\"Hidden/{name}\\\" {{ SubShader {{ Pass {{ }} }} }}\\n{padding}\"}}"));

            var result = ShaderOps.Read(P($"{{\"name\":\"{name}\",\"path\":\"{TempFolder}\"}}"));

            Assert.IsTrue((bool)result.Data["contentsEncoded"]);
            Assert.IsNotEmpty((string)result.Data["encodedContents"]);
        }

        [Test]
        public void UpdateOverwritesAndNeedsContents()
        {
            var name = Name("Update");
            ShaderOps.Create(P($"{{\"name\":\"{name}\",\"path\":\"{TempFolder}\"}}"));

            var empty = ShaderOps.Update(P($"{{\"name\":\"{name}\",\"path\":\"{TempFolder}\"}}"));
            var done = ShaderOps.Update(P($"{{\"name\":\"{name}\",\"path\":\"{TempFolder}\",\"contents\":\"Shader \\\"Hidden/{name}\\\" {{ SubShader {{ Pass {{ }} }} }}\"}}"));

            Assert.AreEqual("Content is required for the 'update' action.", empty.Error);
            Assert.IsTrue(done.IsSuccess, done.Error);
            StringAssert.Contains($"Hidden/{name}", File.ReadAllText($"{TempFolder}/{name}.shader"));
        }

        [Test]
        public void DeleteRemovesTheFileThroughTheAssetDatabase()
        {
            var name = Name("Delete");
            ShaderOps.Create(P($"{{\"name\":\"{name}\",\"path\":\"{TempFolder}\"}}"));

            var result = ShaderOps.Delete(P($"{{\"name\":\"{name}\",\"path\":\"{TempFolder}\"}}"));
            var missing = ShaderOps.Delete(P($"{{\"name\":\"{name}\",\"path\":\"{TempFolder}\"}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.IsFalse(File.Exists($"{TempFolder}/{name}.shader"));
            StringAssert.StartsWith("Shader not found", missing.Error);
        }

        [Test]
        public void ANameIsRequired()
        {
            Assert.AreEqual("Name parameter is required.", ShaderOps.Read(P("{}")).Error);
        }

        [Test]
        public void APathWithTraversalIsRefused()
        {
            var result = ShaderOps.Create(P("{\"name\":\"X\",\"path\":\"Assets/../Outside\"}"));

            StringAssert.Contains("traversal", result.Error);
            Assert.IsFalse(AssetDatabase.IsValidFolder("Assets/../Outside"));
        }
    }
}
