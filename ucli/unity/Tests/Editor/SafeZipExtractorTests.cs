using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>An untrusted model archive can neither escape its folder nor bring code into the project.</summary>
    public class SafeZipExtractorTests
    {
        private string _root;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ucli-zip-tests-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private string Zip(params string[] entries)
        {
            var path = Path.Combine(_root, "model.zip");
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                foreach (var name in entries)
                {
                    using (var writer = new StreamWriter(archive.CreateEntry(name).Open())) writer.Write("x");
                }
            }
            return path;
        }

        [Test]
        public void ModelAndTextureFilesAreUnpackedInTheirFolders()
        {
            var target = Path.Combine(_root, "out");

            var written = SafeZipExtractor.ExtractTo(Zip("scene.gltf", "scene.bin", "textures/base.png"), target);

            CollectionAssert.AreEquivalent(new[] { "scene.gltf", "scene.bin", Path.Combine("textures", "base.png") },
                written.Select(w => w.Substring(Path.GetFullPath(target).Length + 1)));
        }

        [Test]
        public void EntriesThatWouldLeaveTheFolderAreSkipped()
        {
            var target = Path.Combine(_root, "out");

            var written = SafeZipExtractor.ExtractTo(Zip("../escape.png", "a/../../escape2.png", "/rooted.png", "C:/drive.png", "ok.fbx"), target);

            Assert.AreEqual(1, written.Count);
            Assert.IsFalse(File.Exists(Path.Combine(_root, "escape.png")));
            Assert.IsFalse(File.Exists(Path.Combine(_root, "escape2.png")));
        }

        [Test]
        public void CodeAndUnknownFilesAreSkipped()
        {
            var written = SafeZipExtractor.ExtractTo(Zip("Editor/Evil.cs", "Plugin.dll", "Evil.asmdef", "x.meta", "run.sh", "model.obj"), Path.Combine(_root, "out"));

            Assert.AreEqual(new[] { "model.obj" }, written.Select(Path.GetFileName).ToArray());
        }
    }
}
