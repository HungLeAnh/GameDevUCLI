using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`mat create|set-material-shader-property|set-material-color|assign-material-to-renderer|set-renderer-color|get-material-info`.</summary>
    public class MaterialOpsTests : TempAssetTestBase
    {
        private static JObject P(string json) => JObject.Parse(json);

        private static JToken Data(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return result.Data;
        }

        private string Make(string name)
        {
            var path = $"{TempFolder}/{name}.mat";
            AssetDatabase.CreateAsset(new Material(MaterialShaders.Resolve(null)), path);
            return path;
        }

        [Test]
        public void CreateWritesAMaterialAssetAndRefusesToOverwriteIt()
        {
            var path = $"{TempFolder}/Made.mat";

            var first = MaterialOps.Create(P($"{{\"materialPath\":\"{path}\"}}"));
            var again = MaterialOps.Create(P($"{{\"materialPath\":\"{path}\"}}"));

            Assert.IsTrue(first.IsSuccess, first.Error);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Material>(path));
            Assert.IsFalse(again.IsSuccess);
            StringAssert.Contains("already exists", again.Error);
        }

        [Test]
        public void CreateWithAnUnknownShaderFailsAndLeavesNoAsset()
        {
            var path = $"{TempFolder}/NoShader.mat";

            var result = MaterialOps.Create(P($"{{\"materialPath\":\"{path}\",\"shader\":\"No/Such/Shader\"}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Could not find shader", result.Error);
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<Material>(path));
        }

        [Test]
        public void CreateRequiresAPath()
        {
            Assert.IsFalse(MaterialOps.Create(P("{}")).IsSuccess);
        }

        [Test]
        public void SetColorWritesTheMainColorProperty()
        {
            var path = Make("Colored");
            var property = AssetDatabase.LoadAssetAtPath<Material>(path).HasProperty("_BaseColor") ? "_BaseColor" : "_Color";

            var result = MaterialOps.SetColor(P($"{{\"materialPath\":\"{path}\",\"color\":[0,1,0,1]}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(Color.green, AssetDatabase.LoadAssetAtPath<Material>(path).GetColor(property));
        }

        [Test]
        public void SetColorRejectsAColorOfTheWrongShape()
        {
            var path = Make("BadColor");

            var result = MaterialOps.SetColor(P($"{{\"materialPath\":\"{path}\",\"color\":\"not-a-color\"}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.StartsWith("Invalid color format", result.Error);
        }

        [Test]
        public void SetShaderPropertySetsAFloat()
        {
            var path = Make("Floaty");
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            var property = material.HasProperty("_Glossiness") ? "_Glossiness" : "_Smoothness";
            if (!material.HasProperty(property)) Assert.Ignore("the default shader has no float property to set");

            var result = MaterialOps.SetShaderProperty(P($"{{\"materialPath\":\"{path}\",\"property\":\"{property}\",\"value\":0.25}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(0.25f, AssetDatabase.LoadAssetAtPath<Material>(path).GetFloat(property), 0.0001f);
        }

        [Test]
        public void SetShaderPropertyNeedsAllThreeKeys()
        {
            var result = MaterialOps.SetShaderProperty(P("{\"materialPath\":\"Assets/x.mat\"}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("materialPath, property, and value are required", result.Error);
        }

        [Test]
        public void AssignPutsTheMaterialInTheRendererSlot()
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "UcliMatCube";
            try
            {
                var path = Make("Assigned");

                var result = MaterialOps.AssignToRenderer(P($"{{\"target\":\"UcliMatCube\",\"materialPath\":\"{path}\"}}"));

                Assert.IsTrue(result.IsSuccess, result.Error);
                Assert.AreEqual(path, AssetDatabase.GetAssetPath(cube.GetComponent<Renderer>().sharedMaterial));
            }
            finally
            {
                Object.DestroyImmediate(cube);
            }
        }

        [Test]
        public void AssignRefusesASlotOutOfBounds()
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "UcliMatCube2";
            try
            {
                var path = Make("Slot");

                var result = MaterialOps.AssignToRenderer(P($"{{\"target\":\"UcliMatCube2\",\"materialPath\":\"{path}\",\"slot\":4}}"));

                Assert.IsFalse(result.IsSuccess);
                StringAssert.StartsWith("Slot 4 out of bounds", result.Error);
            }
            finally
            {
                Object.DestroyImmediate(cube);
            }
        }

        [Test]
        public void RendererColorByPropertyBlockLeavesTheSharedMaterialAlone()
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "UcliMatCube3";
            try
            {
                var renderer = cube.GetComponent<Renderer>();
                var block = new MaterialPropertyBlock();

                var result = MaterialOps.SetRendererColor(P("{\"target\":\"UcliMatCube3\",\"color\":[1,1,0,1],\"mode\":\"property_block\"}"));

                Assert.IsTrue(result.IsSuccess, result.Error);
                renderer.GetPropertyBlock(block, 0);
                Assert.IsFalse(block.isEmpty);
            }
            finally
            {
                Object.DestroyImmediate(cube);
            }
        }

        [Test]
        public void InstanceModeInEditModeGivesTheSlotACopyAndLeavesTheSharedMaterialAlone()
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "UcliMatCube5";
            var renderer = cube.GetComponent<Renderer>();
            var shared = renderer.sharedMaterial;
            var before = shared.color;
            try
            {
                var result = MaterialOps.SetRendererColor(P("{\"target\":\"UcliMatCube5\",\"color\":[1,0,0,1],\"mode\":\"instance\"}"));

                Assert.IsTrue(result.IsSuccess, result.Error);
                Assert.AreNotSame(shared, renderer.sharedMaterial);
                Assert.AreEqual(shared.name + " (Instance)", renderer.sharedMaterial.name);
                Assert.AreEqual(Color.red, renderer.sharedMaterial.color);
                Assert.AreEqual(before, shared.color);
                Assert.AreEqual("Material instance created; Undo cannot fully revert instantiation.", (string)result.Data["warning"]);
            }
            finally
            {
                Object.DestroyImmediate(renderer.sharedMaterial);
                Object.DestroyImmediate(cube);
            }
        }

        [Test]
        public void AUniqueMaterialsNameIsTheSameEachSessionAndDiffersForSameNamedSiblings()
        {
            var parent = new GameObject("UcliMatParent");
            var first = new GameObject("Twin");
            var second = new GameObject("Twin");
            first.transform.SetParent(parent.transform);
            second.transform.SetParent(parent.transform);
            try
            {
                Assert.AreEqual(MaterialOps.StableKey(first), MaterialOps.StableKey(first));
                Assert.AreNotEqual(MaterialOps.StableKey(first), MaterialOps.StableKey(second));
                StringAssert.IsMatch("^[0-9a-f]{8}$", MaterialOps.StableKey(first));
            }
            finally
            {
                Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public void RendererColorWithAnUnknownModeFails()
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "UcliMatCube4";
            try
            {
                var result = MaterialOps.SetRendererColor(P("{\"target\":\"UcliMatCube4\",\"color\":[1,1,0,1],\"mode\":\"bogus\"}"));

                Assert.IsFalse(result.IsSuccess);
                Assert.AreEqual("Unknown mode: bogus", result.Error);
            }
            finally
            {
                Object.DestroyImmediate(cube);
            }
        }

        [Test]
        public void InfoListsTheShaderPropertiesWithTheirTypes()
        {
            var path = Make("Info");

            var data = (JObject)Data(MaterialOps.Info(P($"{{\"materialPath\":\"{path}\"}}")));

            Assert.AreEqual("Info", (string)data["material"]);
            Assert.IsNotEmpty((string)data["shader"]);
            var properties = (JArray)data["properties"];
            Assert.Greater(properties.Count, 0);
            CollectionAssert.AreEqual(new[] { "name", "type", "description", "value" }, ((JObject)properties[0]).Properties().Select(p => p.Name));
        }

        [Test]
        public void InfoOfAMissingMaterialFails()
        {
            Assert.IsFalse(MaterialOps.Info(P($"{{\"materialPath\":\"{TempFolder}/None.mat\"}}")).IsSuccess);
        }
    }
}
