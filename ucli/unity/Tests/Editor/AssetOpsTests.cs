using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;
#if UNITY_6000_0_OR_NEWER
using PhysMat = UnityEngine.PhysicsMaterial;
#else
using PhysMat = UnityEngine.PhysicMaterial;
#endif

namespace Ucli.Tests
{
    /// <summary>`asset search|info|create|modify|move|duplicate|delete|folder|import`, asserted on the assets they change.</summary>
    public class AssetOpsTests : TempAssetTestBase
    {
        private static readonly string[] DescribeKeys =
        {
            "path", "guid", "assetType", "name", "fileName", "isFolder", "instanceID", "lastWriteTimeUtc", "previewBase64",
            "previewWidth", "previewHeight",
        };

        private static JObject P(string json) => JObject.Parse(json);

        private static JObject Data(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (JObject)result.Data;
        }

        private string MakeMaterial(string name)
        {
            var path = $"{TempFolder}/{name}.mat";
            AssetDatabase.CreateAsset(new Material(MaterialShaders.Resolve(null)), path);
            return path;
        }

        // ---- info ----

        [Test]
        public void InfoDescribesAnAssetWithTheKeysTheGoldensShow()
        {
            var path = MakeMaterial("Info");

            var data = Data(AssetOps.Info(P($"{{\"path\":\"{path}\"}}")));

            CollectionAssert.AreEqual(DescribeKeys, data.Properties().Select(p => p.Name));
            Assert.AreEqual(path, (string)data["path"]);
            Assert.AreEqual(AssetDatabase.AssetPathToGUID(path), (string)data["guid"]);
            Assert.AreEqual("UnityEngine.Material", (string)data["assetType"]);
            Assert.AreEqual("Info", (string)data["name"]);
            Assert.AreEqual("Info.mat", (string)data["fileName"]);
            Assert.IsFalse((bool)data["isFolder"]);
            Assert.AreNotEqual(0, (int)data["instanceID"]);
            Assert.IsTrue(((string)data["lastWriteTimeUtc"]).EndsWith("Z"));
            Assert.AreEqual(JTokenType.Null, data["previewBase64"].Type);
            Assert.AreEqual(0, (int)data["previewWidth"]);
        }

        [Test]
        public void InfoOfAFolderSaysSo()
        {
            var data = Data(AssetOps.Info(P($"{{\"path\":\"{TempFolder}\"}}")));

            Assert.IsTrue((bool)data["isFolder"]);
            Assert.AreEqual("UnityEditor.DefaultAsset", (string)data["assetType"]);
        }

        [Test]
        public void InfoOfAMissingAssetNamesThePath()
        {
            var result = AssetOps.Info(P($"{{\"path\":\"{TempFolder}/NoSuchAsset.mat\"}}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual($"Asset not found at path: {TempFolder}/NoSuchAsset.mat", result.Error);
        }

        [Test]
        public void ABadOrMissingPathIsRefusedWithAMessage()
        {
            StringAssert.Contains("'path' is required", AssetOps.Info(new JObject()).Error);
            StringAssert.Contains("Path traversal", AssetOps.Info(P("{\"path\":\"Assets/../ProjectSettings\"}")).Error);
        }

        [Test]
        public void ADriveLetterPathIsRefusedForWhatItIsNotAsTraversal()
        {
            var error = AssetOps.Info(P("{\"path\":\"C:/Temp/x.mat\"}")).Error;

            StringAssert.Contains("drive letter", error);
            StringAssert.DoesNotContain("traversal", error);
        }

        // ---- search ----

        [Test]
        public void SearchFindsByNameAndTypeInsideAFolderAndPages()
        {
            MakeMaterial("Alpha");
            MakeMaterial("Beta");
            AssetDatabase.CreateAsset(new PhysMat(), $"{TempFolder}/Gamma.physicMaterial");

            var all = Data(AssetOps.Search(P($"{{\"path\":\"{TempFolder}\"}}")));
            var materials = Data(AssetOps.Search(P($"{{\"path\":\"{TempFolder}\",\"filterType\":\"Material\"}}")));
            var named = Data(AssetOps.Search(P($"{{\"searchPattern\":\"Alpha\",\"path\":\"{TempFolder}\"}}")));
            var paged = Data(AssetOps.Search(P($"{{\"path\":\"{TempFolder}\",\"pageSize\":1,\"pageNumber\":2}}")));

            Assert.AreEqual(3, (int)all["totalAssets"]);
            CollectionAssert.AreEqual(new[] { "totalAssets", "pageSize", "pageNumber", "assets" }, all.Properties().Select(p => p.Name));
            Assert.AreEqual(50, (int)all["pageSize"]);
            Assert.AreEqual(1, (int)all["pageNumber"]);
            Assert.AreEqual(2, (int)materials["totalAssets"]);
            Assert.AreEqual(1, (int)named["totalAssets"]);
            Assert.AreEqual($"{TempFolder}/Alpha.mat", (string)named["assets"][0]["path"]);
            Assert.AreEqual(3, (int)paged["totalAssets"]);
            Assert.AreEqual(1, ((JArray)paged["assets"]).Count);
            Assert.AreEqual(2, (int)paged["pageNumber"]);
            CollectionAssert.AreEqual(DescribeKeys, ((JObject)paged["assets"][0]).Properties().Select(p => p.Name));
        }

        [Test]
        public void SearchInAPathThatIsNotAFolderIsAnErrorNotAWholeProjectSearch()
        {
            var path = MakeMaterial("NotAFolder");

            var result = AssetOps.Search(P($"{{\"path\":\"{path}\"}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("is not a folder", result.Error);
        }

        // ---- create ----

        [Test]
        public void CreateMakesAMaterialWithTheDefaultShaderAndTheGivenProperties()
        {
            var path = $"{TempFolder}/Made.mat";

            var data = Data(AssetOps.Create(P($"{{\"path\":\"{path}\",\"assetType\":\"Material\",\"properties\":{{\"color\":[1,0,0,1]}}}}")));

            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            Assert.IsNotNull(material);
            Assert.AreEqual(MaterialShaders.Resolve(null), material.shader);
            Assert.AreEqual(Color.red, material.color);
            Assert.AreEqual(path, (string)data["path"]);
            Assert.AreEqual("UnityEngine.Material", (string)data["assetType"]);
        }

        [Test]
        public void CreateAMaterialWithANamedShaderUsesIt()
        {
            var path = $"{TempFolder}/Unlit.mat";

            Data(AssetOps.Create(P($"{{\"path\":\"{path}\",\"assetType\":\"material\",\"properties\":{{\"shader\":\"Sprites/Default\"}}}}")));

            Assert.AreEqual("Sprites/Default", AssetDatabase.LoadAssetAtPath<Material>(path).shader.name);
        }

        [Test]
        public void CreateAMaterialWithAnUnknownShaderFailsAndMakesNothing()
        {
            var path = $"{TempFolder}/Broken.mat";

            var result = AssetOps.Create(P($"{{\"path\":\"{path}\",\"assetType\":\"Material\",\"properties\":{{\"shader\":\"No/Such/Shader\"}}}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("No/Such/Shader", result.Error);
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<Material>(path));
        }

        [Test]
        public void CreateMakesAFolderTheSameAsTheFolderAction()
        {
            var data = Data(AssetOps.Create(P($"{{\"path\":\"{TempFolder}/A/B\",\"assetType\":\"Folder\"}}")));

            Assert.IsTrue(AssetDatabase.IsValidFolder($"{TempFolder}/A/B"));
            Assert.IsTrue((bool)data["isFolder"]);
        }

        [Test]
        public void CreateAddsTheExtensionOfTheTypeWhenThePathHasNone()
        {
            var data = Data(AssetOps.Create(P($"{{\"path\":\"{TempFolder}/NoExtension\",\"assetType\":\"Material\"}}")));

            Assert.AreEqual($"{TempFolder}/NoExtension.mat", (string)data["path"]);
        }

        [Test]
        public void CreateMakesAScriptableObjectByClassNameAndSetsItsFields()
        {
            var path = $"{TempFolder}/Settings.asset";

            Data(AssetOps.Create(P($"{{\"path\":\"{path}\",\"assetType\":\"SampleSettings\",\"properties\":{{\"level\":7,\"title\":\"Hi\"}}}}")));

            var settings = AssetDatabase.LoadAssetAtPath<SampleSettings>(path);
            Assert.IsNotNull(settings);
            Assert.AreEqual(7, settings.level);
            Assert.AreEqual("Hi", settings.title);
        }

        [Test]
        public void CreateMakesAPhysicsMaterial()
        {
            var data = Data(AssetOps.Create(P($"{{\"path\":\"{TempFolder}/Bouncy.physicMaterial\",\"assetType\":\"PhysicsMaterial\",\"properties\":{{\"bounciness\":0.5}}}}")));

            Assert.AreEqual(0.5f, AssetDatabase.LoadAssetAtPath<PhysMat>((string)data["path"]).bounciness, 1e-4f);
        }

        [Test]
        public void CreateRefusesAnExistingAssetAnAnUnknownTypeAndMissingParts()
        {
            var path = MakeMaterial("Taken");

            Assert.AreEqual($"Asset already exists at path: {path}", AssetOps.Create(P($"{{\"path\":\"{path}\",\"assetType\":\"Material\"}}")).Error);
            StringAssert.Contains("not supported", AssetOps.Create(P($"{{\"path\":\"{TempFolder}/X.thing\",\"assetType\":\"Gizmo\"}}")).Error);
            StringAssert.Contains("'assetType' is required", AssetOps.Create(P($"{{\"path\":\"{TempFolder}/X.mat\"}}")).Error);
            StringAssert.Contains("'path' is required", AssetOps.Create(P("{\"assetType\":\"Material\"}")).Error);
        }

        // ---- folder ----

        [Test]
        public void FolderMakesTheFolderAndItsMissingParents()
        {
            var data = Data(AssetOps.Folder(P($"{{\"path\":\"{TempFolder}/One/Two\"}}")));

            Assert.IsTrue(AssetDatabase.IsValidFolder($"{TempFolder}/One/Two"));
            Assert.IsTrue((bool)data["isFolder"]);
            Assert.AreEqual("Two", (string)data["name"]);
        }

        [Test]
        public void FolderThatExistsIsAnsweredAndAnAssetInTheWayIsAnError()
        {
            var made = AssetOps.Folder(P($"{{\"path\":\"{TempFolder}\"}}"));
            var path = MakeMaterial("InTheWay");

            Assert.IsTrue(made.IsSuccess);
            StringAssert.StartsWith("Folder already exists", made.Message);
            StringAssert.Contains("not a folder", AssetOps.Folder(P($"{{\"path\":\"{path}\"}}")).Error);
        }

        // ---- modify ----

        [Test]
        public void ModifySetsAMaterialsColorAndSavesIt()
        {
            var path = MakeMaterial("Paint");

            var data = Data(AssetOps.Modify(P($"{{\"path\":\"{path}\",\"properties\":{{\"color\":[0,1,0,1]}}}}")));

            AssetDatabase.ImportAsset(path);
            Assert.AreEqual(Color.green, AssetDatabase.LoadAssetAtPath<Material>(path).color);
            Assert.AreEqual(path, (string)data["path"]);
        }

        [Test]
        public void ModifySetsAShaderPropertyOfAMaterialByItsName()
        {
            var path = $"{TempFolder}/Sprite.mat";
            AssetDatabase.CreateAsset(new Material(Shader.Find("Sprites/Default")), path);

            Data(AssetOps.Modify(P($"{{\"path\":\"{path}\",\"properties\":{{\"_Color\":[0,0,1,1]}}}}")));

            Assert.AreEqual(Color.blue, AssetDatabase.LoadAssetAtPath<Material>(path).GetColor("_Color"));
        }

        [Test]
        public void ModifySetsAComponentFieldOnAPrefabAsset()
        {
            var path = $"{TempFolder}/Part.prefab";
            PrefabUtility.SaveAsPrefabAsset(Root, path);

            Data(AssetOps.Modify(P($"{{\"path\":\"{path}\",\"properties\":{{\"SampleBehaviour\":{{\"health\":42}}}}}}")));

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.AreEqual(42, prefab.GetComponent<SampleBehaviour>().health);
        }

        [Test]
        public void ModifySetsAScriptableObjectsFields()
        {
            var path = $"{TempFolder}/Cfg.asset";
            AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<SampleSettings>(), path);

            Data(AssetOps.Modify(P($"{{\"path\":\"{path}\",\"properties\":{{\"level\":9}}}}")));

            Assert.AreEqual(9, AssetDatabase.LoadAssetAtPath<SampleSettings>(path).level);
        }

        [Test]
        public void ModifyThatChangesNothingSaysWhyInsteadOfSucceedingSilently()
        {
            var path = MakeMaterial("Same");

            var result = AssetOps.Modify(P($"{{\"path\":\"{path}\",\"properties\":{{\"noSuchField\":1}}}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("noSuchField", result.Error);
            StringAssert.Contains("'properties' are required", AssetOps.Modify(P($"{{\"path\":\"{path}\"}}")).Error);
        }

        // ---- move ----

        [Test]
        public void MoveRelocatesTheAssetKeepingItsGuidAndMakesTheDestinationFolder()
        {
            var path = MakeMaterial("Mover");
            var guid = AssetDatabase.AssetPathToGUID(path);
            var destination = $"{TempFolder}/Sub/Moved.mat";

            var data = Data(AssetOps.Move(P($"{{\"path\":\"{path}\",\"destination\":\"{destination}\"}}")));

            Assert.IsNull(AssetDatabase.LoadAssetAtPath<Material>(path));
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Material>(destination));
            Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(destination));
            Assert.AreEqual(destination, (string)data["path"]);
            Assert.AreEqual(guid, (string)data["guid"]);
        }

        [Test]
        public void MoveRenamesInPlace()
        {
            var path = MakeMaterial("Before");

            Data(AssetOps.Move(P($"{{\"path\":\"{path}\",\"destination\":\"{TempFolder}/After.mat\"}}")));

            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Material>($"{TempFolder}/After.mat"));
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<Material>(path));
        }

        [Test]
        public void MoveMovesAFolderWithItsContents()
        {
            AssetPaths.EnsureFolder($"{TempFolder}/Box");
            AssetDatabase.CreateAsset(new Material(MaterialShaders.Resolve(null)), $"{TempFolder}/Box/Inside.mat");

            Data(AssetOps.Move(P($"{{\"path\":\"{TempFolder}/Box\",\"destination\":\"{TempFolder}/Crate\"}}")));

            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Material>($"{TempFolder}/Crate/Inside.mat"));
            Assert.IsFalse(AssetDatabase.IsValidFolder($"{TempFolder}/Box"));
        }

        [Test]
        public void MoveRefusesAMissingSourceAnExistingDestinationAndMissingParts()
        {
            var a = MakeMaterial("A");
            var b = MakeMaterial("B");

            StringAssert.Contains("Source asset not found", AssetOps.Move(P($"{{\"path\":\"{TempFolder}/Nope.mat\",\"destination\":\"{TempFolder}/X.mat\"}}")).Error);
            StringAssert.Contains("already exists", AssetOps.Move(P($"{{\"path\":\"{a}\",\"destination\":\"{b}\"}}")).Error);
            StringAssert.Contains("'destination' path is required", AssetOps.Move(P($"{{\"path\":\"{a}\"}}")).Error);
            StringAssert.Contains("Path traversal", AssetOps.Move(P($"{{\"path\":\"{a}\",\"destination\":\"Assets/../Out.mat\"}}")).Error);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Material>(a), "a refused move leaves the source where it was");
        }

        [Test]
        public void MoveRefusesTheAssetsRoot()
        {
            var result = AssetOps.Move(P("{\"path\":\"Assets\",\"destination\":\"Assets2\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("root folder", result.Error);
        }

        // ---- duplicate ----

        [Test]
        public void DuplicateCopiesTheAssetToTheDestinationAndLeavesTheSource()
        {
            var path = MakeMaterial("Orig");
            var destination = $"{TempFolder}/Copies/Copy.mat";

            var data = Data(AssetOps.Duplicate(P($"{{\"path\":\"{path}\",\"destination\":\"{destination}\"}}")));

            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Material>(path));
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Material>(destination));
            Assert.AreNotEqual(AssetDatabase.AssetPathToGUID(path), (string)data["guid"]);
            Assert.AreEqual(destination, (string)data["path"]);
        }

        [Test]
        public void DuplicateWithoutADestinationTakesAFreeNameBesideTheSource()
        {
            var path = MakeMaterial("Twin");

            var data = Data(AssetOps.Duplicate(P($"{{\"path\":\"{path}\"}}")));

            Assert.AreEqual($"{TempFolder}/Twin 1.mat", (string)data["path"]);
        }

        [Test]
        public void DuplicateRefusesAMissingSourceAndATakenDestination()
        {
            var a = MakeMaterial("DupA");
            var b = MakeMaterial("DupB");

            StringAssert.Contains("Source asset not found", AssetOps.Duplicate(P($"{{\"path\":\"{TempFolder}/Nope.mat\"}}")).Error);
            StringAssert.Contains("already exists at destination", AssetOps.Duplicate(P($"{{\"path\":\"{a}\",\"destination\":\"{b}\"}}")).Error);
        }

        // ---- delete ----

        [Test]
        public void DeleteRemovesTheAssetFromTheProjectAndSaysSo()
        {
            var path = MakeMaterial("Doomed");

            var result = AssetOps.Delete(P($"{{\"path\":\"{path}\"}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual($"Asset '{path}' deleted successfully.", result.Message);
            Assert.IsNull(result.Data);
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<Material>(path));
            Assert.IsFalse(System.IO.File.Exists(ProjectFiles.DiskPath(path)));
        }

        [Test]
        public void DeleteRefusesAMissingAssetAndTheProjectRoots()
        {
            StringAssert.Contains("Asset not found", AssetOps.Delete(P($"{{\"path\":\"{TempFolder}/Nope.mat\"}}")).Error);
            StringAssert.Contains("root folder", AssetOps.Delete(P("{\"path\":\"Assets\"}")).Error);
            StringAssert.Contains("root folder", AssetOps.Delete(P("{\"path\":\"Packages\"}")).Error);
            Assert.IsTrue(AssetDatabase.IsValidFolder("Assets"));
        }

        // ---- import ----

        [Test]
        public void ImportReimportsAnExistingAssetAndDescribesIt()
        {
            var path = MakeMaterial("Again");

            var result = AssetOps.Import(P($"{{\"path\":\"{path}\"}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual($"Asset '{path}' reimported.", result.Message);
            Assert.AreEqual(path, (string)result.Data["path"]);
            StringAssert.Contains("Asset not found", AssetOps.Import(P($"{{\"path\":\"{TempFolder}/Nope.png\"}}")).Error);
        }
    }
}
