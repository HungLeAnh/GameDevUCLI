using System.IO;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>Captured PNGs (`cam screenshot`, `uitk render-ui`) land only in an Assets/ folder, made and imported by the AssetDatabase.</summary>
    public class ProjectPngWriterTests : TempAssetTestBase
    {
        private static readonly byte[] Png = new Texture2D(2, 2).EncodeToPNG();

        [TestCase("C:/Windows")]
        [TestCase("../outside")]
        [TestCase("Assets/../../outside")]
        [TestCase("Packages/com.gamedev.ucli")]
        public void AFolderOutsideAssetsIsRefusedAndNothingIsWritten(string folder)
        {
            var error = ProjectPngWriter.TryWrite(Png, folder, "x.png", "d.png", out var assetPath, out var fullPath);

            Assert.AreEqual($"Output folder '{folder}' must be a folder under Assets/ (no drive letter, no '..').", error);
            Assert.IsNull(assetPath);
            Assert.IsNull(fullPath);
        }

        [Test]
        public void ANewSubfolderIsMadeAndTheFileImported()
        {
            var error = ProjectPngWriter.TryWrite(Png, TempFolder + "/Shots/Deep", "../../escape", "d.png", out var assetPath, out var fullPath);

            Assert.IsNull(error);
            Assert.AreEqual(TempFolder + "/Shots/Deep/escape.png", assetPath);
            Assert.IsTrue(AssetDatabase.IsValidFolder(TempFolder + "/Shots/Deep"));
            Assert.IsTrue(File.Exists(fullPath));
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath));
        }

        [Test]
        public void NoFileNameUsesTheCallersDefault()
        {
            var error = ProjectPngWriter.TryWrite(Png, TempFolder, null, "ui-render-1.png", out var assetPath, out _);

            Assert.IsNull(error);
            Assert.AreEqual(TempFolder + "/ui-render-1.png", assetPath);
        }
    }
}
