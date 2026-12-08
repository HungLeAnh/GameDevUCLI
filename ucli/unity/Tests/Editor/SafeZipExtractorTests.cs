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

        [TestCase("..\\x.png")]
        [TestCase("a\\..\\..\\y.png")]
        [TestCase("C:/drive.png")]
        [TestCase("/rooted.png")]
        [TestCase("\\rooted2.png")]
        public void AnEntryThatWouldLandOutsideTheFolderIsSkippedAndNothingIsWrittenOutside(string name)
        {
            var target = Path.Combine(_root, "out");
            var zip = Zip(name, "ok.fbx");

            var written = SafeZipExtractor.ExtractTo(zip, target);

            Assert.AreEqual(new[] { "ok.fbx" }, written.Select(Path.GetFileName).ToArray());
            var outside = Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)
                .Where(f => f != zip && !f.StartsWith(target + Path.DirectorySeparatorChar)).ToArray();
            CollectionAssert.IsEmpty(outside);
        }

        [Test]
        public void AnExistingDestinationFileStopsTheExtractionBeforeAnythingIsWritten()
        {
            var target = Path.Combine(_root, "out");
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "ok.fbx"), "mine");
            var zip = Zip("a.png", "ok.fbx", "z.png");

            Assert.Throws<IOException>(() => SafeZipExtractor.ExtractTo(zip, target));

            Assert.AreEqual(new[] { "ok.fbx" }, Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories).Select(Path.GetFileName).ToArray());
            Assert.AreEqual("mine", File.ReadAllText(Path.Combine(target, "ok.fbx")));
        }

        [Test]
        public void TwoEntriesForTheSameFileStopTheExtractionBeforeAnythingIsWritten()
        {
            var target = Path.Combine(_root, "out");
            var zip = Zip("a.png", "dup.png", "DUP.png");

            Assert.Throws<IOException>(() => SafeZipExtractor.ExtractTo(zip, target));

            Assert.IsFalse(Directory.Exists(target) && Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories).Any());
        }

        [Test]
        public void TheBytesActuallyWrittenAreCountedAndAnOversizedArchiveLeavesNothingBehind()
        {
            var target = Path.Combine(_root, "out");
            var zip = Path.Combine(_root, "big.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                foreach (var name in new[] { "a.png", "b.png" })
                {
                    using (var stream = archive.CreateEntry(name).Open()) stream.Write(new byte[600], 0, 600);
                }
            }

            var refused = Assert.Throws<InvalidDataException>(() => SafeZipExtractor.ExtractTo(zip, target, maxTotalBytes: 1000));

            StringAssert.Contains("more than 1000 bytes", refused.Message);
            Assert.IsFalse(Directory.Exists(target) && Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories).Any());
        }

        [Test]
        public void TheDefaultCapIsOneGigabyte()
        {
            Assert.AreEqual(1L << 30, SafeZipExtractor.MaxTotalBytes);
        }
    }
}
