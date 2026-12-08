using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`phys create-physics-material|configure-physics-material|assign-physics-material`, in a scratch asset folder.</summary>
    public class PhysicsMaterialOpsTests : TempAssetTestBase
    {
        private GameObject _cube;

        private static JObject P(string json) => JObject.Parse(json);

        private static void AssertOk(UcliToolResult result) => Assert.IsTrue(result.IsSuccess, result.Error);

#if UNITY_6000_0_OR_NEWER
        private static PhysicsMaterial Load3D(string path) => AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
#else
        private static PhysicMaterial Load3D(string path) => AssetDatabase.LoadAssetAtPath<PhysicMaterial>(path);
#endif

        [SetUp]
        public void MakeCube() => _cube = GameObject.CreatePrimitive(PrimitiveType.Cube);

        [TearDown]
        public void DestroyCube() => Object.DestroyImmediate(_cube);

        [Test]
        public void CreateMakesTheAssetAndAnswersTheGoldenShape()
        {
            var result = PhysicsMaterialOps.Create(P($"{{\"name\":\"Slick\",\"path\":\"{TempFolder}\"}}"));

            AssertOk(result);
            var path = TempFolder + "/Slick.physicMaterial";
            CollectionAssert.AreEqual(new[] { "path", "dimension", "dynamicFriction", "staticFriction", "bounciness", "frictionCombine", "bounceCombine" },
                ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual(path, (string)result.Data["path"]);
            Assert.AreEqual(0.6f, (float)result.Data["dynamicFriction"], 1e-6f);
            Assert.AreEqual("Average", (string)result.Data["frictionCombine"]);
            Assert.IsNotNull(Load3D(path));
        }

        [Test]
        public void CreateTakesTheValuesAndCombineModesGiven()
        {
            var result = PhysicsMaterialOps.Create(P($"{{\"name\":\"Grippy\",\"path\":\"{TempFolder}\",\"dynamic_friction\":1.2,\"bounciness\":0.3,\"friction_combine\":\"maximum\"}}"));

            AssertOk(result);
            var material = Load3D(TempFolder + "/Grippy.physicMaterial");
            Assert.AreEqual(1.2f, material.dynamicFriction, 1e-5f);
            Assert.AreEqual(0.3f, material.bounciness, 1e-5f);
            Assert.AreEqual("Maximum", (string)result.Data["frictionCombine"]);
        }

        [Test]
        public void CreateInAFolderThatDoesNotExistMakesTheFolder()
        {
            var result = PhysicsMaterialOps.Create(P($"{{\"name\":\"Deep\",\"path\":\"{TempFolder}/A/B\"}}"));

            AssertOk(result);
            Assert.IsTrue(AssetDatabase.IsValidFolder(TempFolder + "/A/B"));
        }

        [Test]
        public void CreateATwoDMaterialUsesFrictionAndBounciness()
        {
            var result = PhysicsMaterialOps.Create(P($"{{\"name\":\"Flat\",\"path\":\"{TempFolder}\",\"dimension\":\"2d\",\"friction\":0.9}}"));

            AssertOk(result);
            CollectionAssert.AreEqual(new[] { "path", "dimension", "friction", "bounciness" }, ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual(0.9f, AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>(TempFolder + "/Flat.physicsMaterial2D").friction, 1e-5f);
        }

        [Test]
        public void CreateRefusesAnExistingMaterialAndABadRequest()
        {
            PhysicsMaterialOps.Create(P($"{{\"name\":\"Twice\",\"path\":\"{TempFolder}\"}}"));

            StringAssert.StartsWith("A physics material already exists at", PhysicsMaterialOps.Create(P($"{{\"name\":\"Twice\",\"path\":\"{TempFolder}\"}}")).Error);
            Assert.AreEqual("'name' parameter is required.", PhysicsMaterialOps.Create(P("{}")).Error);
            Assert.AreEqual("Folder path must be under Assets/.", PhysicsMaterialOps.Create(P("{\"name\":\"X\",\"path\":\"Packages/com.x\"}")).Error);
            Assert.AreEqual("Invalid folder path.", PhysicsMaterialOps.Create(P("{\"name\":\"X\",\"path\":\"Assets/../Out\"}")).Error);
        }

        [Test]
        public void ConfigureSetsTheValuesAndNamesWhatChanged()
        {
            PhysicsMaterialOps.Create(P($"{{\"name\":\"Tune\",\"path\":\"{TempFolder}\"}}"));
            var path = TempFolder + "/Tune.physicMaterial";

            var result = PhysicsMaterialOps.Configure(P($"{{\"path\":\"{path}\",\"properties\":{{\"bounciness\":0.5,\"frictionCombine\":\"Multiply\"}}}}"));

            AssertOk(result);
            CollectionAssert.AreEqual(new[] { "path", "changed" }, ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            CollectionAssert.AreEqual(new[] { "bounciness", "frictionCombine" }, result.Data["changed"].Select(t => (string)t).ToArray());
            Assert.AreEqual(0.5f, Load3D(path).bounciness, 1e-5f);
        }

        [Test]
        public void ConfigureWithAnUnknownNameOrAMissingAssetFails()
        {
            PhysicsMaterialOps.Create(P($"{{\"name\":\"Tune\",\"path\":\"{TempFolder}\"}}"));
            var path = TempFolder + "/Tune.physicMaterial";

            Assert.AreEqual("Unknown 3D physics material property(ies): shine.", PhysicsMaterialOps.Configure(P($"{{\"path\":\"{path}\",\"properties\":{{\"shine\":1}}}}")).Error);
            StringAssert.StartsWith("No 3D physics material found at:", PhysicsMaterialOps.Configure(P($"{{\"path\":\"{TempFolder}/Nope.physicMaterial\",\"properties\":{{\"bounciness\":1}}}}")).Error);
            Assert.AreEqual("'properties' parameter is required and must be a non-empty object.", PhysicsMaterialOps.Configure(P($"{{\"path\":\"{path}\"}}")).Error);
        }

        [Test]
        public void AssignPutsTheMaterialOnTheCollider()
        {
            PhysicsMaterialOps.Create(P($"{{\"name\":\"Put\",\"path\":\"{TempFolder}\"}}"));
            var path = TempFolder + "/Put.physicMaterial";

            var result = PhysicsMaterialOps.Assign(P($"{{\"target\":\"{ObjectIds.Of(_cube)}\",\"material_path\":\"{path}\"}}"));

            AssertOk(result);
            CollectionAssert.AreEqual(new[] { "gameObject", "collider", "materialPath" }, ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual("BoxCollider", (string)result.Data["collider"]);
            Assert.AreSame(Load3D(path), _cube.GetComponent<BoxCollider>().sharedMaterial);
        }

        [Test]
        public void AssignNamesWhatIsMissing()
        {
            PhysicsMaterialOps.Create(P($"{{\"name\":\"Put\",\"path\":\"{TempFolder}\"}}"));
            var path = TempFolder + "/Put.physicMaterial";

            Assert.AreEqual("'material_path' parameter is required.", PhysicsMaterialOps.Assign(P("{\"target\":\"x\"}")).Error);
            Assert.AreEqual("GameObject not found: 'Ghost'.", PhysicsMaterialOps.Assign(P($"{{\"target\":\"Ghost\",\"material_path\":\"{path}\"}}")).Error);
            StringAssert.StartsWith("No physics material found at path:", PhysicsMaterialOps.Assign(P($"{{\"target\":\"{ObjectIds.Of(_cube)}\",\"material_path\":\"{TempFolder}/Nope.physicMaterial\"}}")).Error);
            Object.DestroyImmediate(_cube.GetComponent<BoxCollider>());
            Assert.AreEqual($"No suitable collider found on '{_cube.name}'.", PhysicsMaterialOps.Assign(P($"{{\"target\":\"{ObjectIds.Of(_cube)}\",\"material_path\":\"{path}\"}}")).Error);
        }
    }
}
