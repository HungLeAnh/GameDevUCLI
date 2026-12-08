using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>`uitk create|read|update|delete|list|link-stylesheet`.</summary>
    public class UiFileOpsTests : TempAssetTestBase
    {
        private const string Uxml = "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:Label name=\"title\" text=\"Hi\" /></ui:UXML>";

        private static JObject P(string path, string contents = null)
        {
            var p = new JObject { ["path"] = path };
            if (contents != null) p["contents"] = contents;
            return p;
        }

        [Test]
        public void CreateWritesUtf8WithoutABomAndAddsTheEditorExtensionMode()
        {
            var path = $"{TempFolder}/A.uxml";

            var result = UiFileOps.Create(P(path, Uxml));

            Assert.IsTrue(result.IsSuccess, result.Error);
            var bytes = File.ReadAllBytes(path);
            Assert.AreNotEqual(0xEF, bytes[0]);
            StringAssert.Contains("editor-extension-mode=\"False\"", File.ReadAllText(path));
        }

        [Test]
        public void CreateRefusesInvalidUxmlAndAnExistingFile()
        {
            var path = $"{TempFolder}/B.uxml";

            var invalid = UiFileOps.Create(P(path, "<ui:UXML><x></ui:UXML>"));
            UiFileOps.Create(P(path, Uxml));
            var again = UiFileOps.Create(P(path, Uxml));

            StringAssert.Contains("UXML validation failed", invalid.Error);
            Assert.IsFalse(File.Exists($"{TempFolder}/missing.uxml"));
            StringAssert.StartsWith("File already exists", again.Error);
        }

        [Test]
        public void ReadReturnsTheTextBase64AndTheLength()
        {
            var path = $"{TempFolder}/C.uss";
            UiFileOps.Create(P(path, ".a { color: red; }"));

            var result = UiFileOps.Read(P(path));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(".a { color: red; }", (string)result.Data["contents"]);
            Assert.IsTrue((bool)result.Data["contentsEncoded"]);
            Assert.AreEqual(18, (int)result.Data["lengthBytes"]);
        }

        [Test]
        public void UpdateReplacesTheTextOfAnExistingFileOnly()
        {
            var path = $"{TempFolder}/D.uss";
            var missing = UiFileOps.Update(P(path, ".a { }"));
            UiFileOps.Create(P(path, ".a { }"));

            var done = UiFileOps.Update(P(path, ".b { }"));

            StringAssert.StartsWith("File not found", missing.Error);
            Assert.IsTrue(done.IsSuccess, done.Error);
            Assert.AreEqual(".b { }", File.ReadAllText(path));
        }

        [Test]
        public void TheExtensionAndTheFolderAreChecked()
        {
            StringAssert.StartsWith("Invalid file extension", UiFileOps.Create(P($"{TempFolder}/x.txt", "a")).Error);
            StringAssert.Contains("must be under Assets/", UiFileOps.Create(P("Packages/x.uss", "a")).Error);
        }

        [Test]
        public void LinkStylesheetAddsTheStyleOnceToAUxmlFile()
        {
            var uxml = $"{TempFolder}/E.uxml";
            var uss = $"{TempFolder}/E.uss";
            UiFileOps.Create(P(uxml, Uxml));
            UiFileOps.Create(P(uss, ".a { }"));
            var args = new JObject { ["path"] = uxml, ["stylesheet"] = uss };

            var first = UiFileOps.LinkStylesheet(args);
            var second = UiFileOps.LinkStylesheet(args);

            Assert.IsTrue(first.IsSuccess, first.Error);
            Assert.IsTrue(second.IsSuccess, second.Error);
            Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(uxml), "<Style ").Count + System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(uxml), "<ui:Style ").Count);
        }

        [Test]
        public void ListShowsTheUiAssetsOfAFolder()
        {
            UiFileOps.Create(P($"{TempFolder}/F.uxml", Uxml));

            var result = UiFileOps.List(new JObject { ["path"] = TempFolder });

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(1, (int)result.Data["pageNumber"]);
            Assert.GreaterOrEqual((int)result.Data["total"], 1);
        }

        [Test]
        public void DeleteRemovesTheFile()
        {
            var path = $"{TempFolder}/G.uss";
            UiFileOps.Create(P(path, ".a { }"));

            var result = UiFileOps.Delete(P(path));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.IsFalse(File.Exists(path));
        }
    }
}
