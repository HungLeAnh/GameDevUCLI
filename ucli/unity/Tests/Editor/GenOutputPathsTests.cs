using System.Collections.Generic;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>Output folders stay under Assets/; file names are safe and never overwrite.</summary>
    public class GenOutputPathsTests
    {
        [Test]
        public void NoFolderGivenMeansTheDefaultSubfolder()
        {
            Assert.IsTrue(GenOutputPaths.TryResolveFolder(null, "Images", out var folder, out _));
            Assert.AreEqual("Assets/Generated/Images", folder);
        }

        [TestCase("Assets/Art/Gen/", "Assets/Art/Gen")]
        [TestCase("Assets\\Art", "Assets/Art")]
        [TestCase("Art/Gen", "Assets/Art/Gen")]
        [TestCase("Assets", "Assets")]
        public void AFolderUnderAssetsIsKept(string requested, string expected)
        {
            Assert.IsTrue(GenOutputPaths.TryResolveFolder(requested, "Images", out var folder, out var error), error);
            Assert.AreEqual(expected, folder);
        }

        [TestCase("Packages/com.x")]
        [TestCase("Assets/../ProjectSettings")]
        [TestCase("C:/Windows")]
        [TestCase("/etc")]
        public void AFolderOutsideAssetsIsRefused(string requested)
        {
            Assert.IsFalse(GenOutputPaths.TryResolveFolder(requested, "Images", out _, out var error));
            Assert.AreEqual(GenOutputPaths.OutsideAssetsError, error);
        }

        [TestCase("red cube!", "red_cube")]
        [TestCase("  ../../evil.cs ", "evilcs")]
        [TestCase("", "asset")]
        [TestCase("***", "asset")]
        public void NamesAreMadeSafe(string raw, string expected)
        {
            Assert.AreEqual(expected, GenOutputPaths.SafeStem(raw));
        }

        [Test]
        public void ALongPromptIsCut()
        {
            Assert.AreEqual(GenOutputPaths.MaxNameLength, GenOutputPaths.SafeStem(new string('a', 300)).Length);
        }

        [Test]
        public void ATakenNameGetsANumber()
        {
            var taken = new HashSet<string> { "Assets/G/a.png", "Assets/G/a_1.png" };

            Assert.AreEqual("Assets/G/a_2.png", GenOutputPaths.UniqueFile("Assets/G", "a", "PNG", taken.Contains));
            Assert.AreEqual("Assets/G/b.wav", GenOutputPaths.UniqueFile("Assets/G", "b", ".wav", taken.Contains));
        }
    }
}
