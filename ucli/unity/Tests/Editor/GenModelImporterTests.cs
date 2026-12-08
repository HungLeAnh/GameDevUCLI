using System.IO;
using System.IO.Compression;
using NUnit.Framework;
using UnityEditor;
using Ucli.Editor.Bridge.Tools;
using Newtonsoft.Json.Linq;

namespace Ucli.Tests
{
    /// <summary>
    /// `gen import-file` against the real AssetDatabase, inside the scratch folder: the copied model becomes an asset
    /// with the requested rig type. The source file lives in the OS temp folder, outside the project.
    /// </summary>
    public class GenModelImporterTests : TempAssetTestBase
    {
        private const string Cube = "o Cube\nv 0 0 0\nv 2 0 0\nv 2 2 0\nv 0 2 0\nv 0 0 2\nv 2 0 2\nv 2 2 2\nv 0 2 2\n"
                                    + "f 1 2 3 4\nf 5 6 7 8\nf 1 2 6 5\nf 2 3 7 6\nf 3 4 8 7\nf 4 1 5 8\n";

        private string _outside;

        [SetUp]
        public void MakeOutsideFolder()
        {
            _outside = Path.Combine(Path.GetTempPath(), "ucli-gen-import-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_outside);
        }

        [TearDown]
        public void RemoveOutsideFolder()
        {
            if (Directory.Exists(_outside)) Directory.Delete(_outside, true);
        }

        private static GenOps Ops() => new GenOps(() => new KeyStore(), () => new GenJobStore(), new UnityModelImportBackend());

        [Test]
        public void ALocalObjBecomesAnAssetWithItsRig()
        {
            var source = Path.Combine(_outside, "crate.obj").Replace('\\', '/');
            File.WriteAllText(source, Cube);

            var result = Ops().ImportFile(new JObject
            {
                ["sourcePath"] = source, ["outputFolder"] = TempFolder + "/Models", ["animationType"] = "generic", ["targetSize"] = 1,
            });

            Assert.IsTrue(result.IsSuccess, result.Error);
            var path = (string)result.Data["asset_path"];
            Assert.AreEqual(TempFolder + "/Models/crate.obj", path);
            Assert.AreEqual(AssetDatabase.AssetPathToGUID(path), (string)result.Data["asset_guid"]);
            var importer = (ModelImporter)AssetImporter.GetAtPath(path);
            Assert.AreEqual(ModelImporterAnimationType.Generic, importer.animationType);
            Assert.IsTrue(AssetDatabase.IsValidFolder(TempFolder + "/Models"), "the folder is made through the AssetDatabase");
        }

        [Test]
        public void AZipIsUnpackedNextToItselfAndItsModelImported()
        {
            var zip = Path.Combine(_outside, "pack.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("model/crate.obj").Open())) writer.Write(Cube);
                using (var writer = new StreamWriter(archive.CreateEntry("model/Evil.cs").Open())) writer.Write("class Evil {}");
            }

            var result = Ops().ImportFile(new JObject { ["sourcePath"] = zip.Replace('\\', '/'), ["outputFolder"] = TempFolder });

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(TempFolder + "/pack/model/crate.obj", (string)result.Data["asset_path"]);
            Assert.IsFalse(File.Exists(TempFolder + "/pack/model/Evil.cs"), "no script is unpacked into the project");
        }
    }
}
