using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// `script read|create|delete|sha|validate` on a throwaway Assets folder outside the project and a store that records what
    /// the asset database would be asked, so no .cs is imported (an import starts a compile and a domain reload).
    /// </summary>
    public class ScriptOpsTests
    {
        private sealed class RecordingStore : IScriptStore
        {
            public readonly List<string> Calls = new List<string>();
            public bool TrashSucceeds = true;

            public void EnsureFolder(string assetFolder) => Calls.Add("folder " + assetFolder);

            public void Imported(string assetPath) => Calls.Add("import " + assetPath);

            public bool Trash(string assetPath)
            {
                Calls.Add("trash " + assetPath);
                return TrashSucceeds && DeleteFromDisk(assetPath);
            }

            public string Root;

            private bool DeleteFromDisk(string assetPath)
            {
                File.Delete(Path.Combine(Path.GetDirectoryName(Root) ?? "", assetPath));
                return true;
            }
        }

        private string _project;
        private string _assets;
        private RecordingStore _store;
        private ScriptOps _ops;
        private List<string> _compiled;
        private IReadOnlyList<ScriptDiagnostic> _compilerSays;

        [SetUp]
        public void MakeProject()
        {
            _project = Path.Combine(Path.GetTempPath(), "ucli-script-" + Guid.NewGuid().ToString("N"));
            _assets = Path.Combine(_project, "Assets");
            Directory.CreateDirectory(_assets);
            _store = new RecordingStore { Root = _assets };
            _compiled = new List<string>();
            _compilerSays = new ScriptDiagnostic[0];
            _ops = new ScriptOps(_store, new ScriptValidator(source =>
            {
                _compiled.Add(source);
                return _compilerSays;
            }), _assets);
        }

        [TearDown]
        public void RemoveProject()
        {
            Directory.Delete(_project, true);
        }

        private static JObject P(string json) => JObject.Parse(json);

        private static JObject Data(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (JObject)result.Data;
        }

        private string Write(string relative, string contents)
        {
            var full = Path.Combine(_assets, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, contents);
            return full;
        }

        // ---- create ----

        [Test]
        public void CreateWritesTheDefaultTemplateWithoutAByteOrderMarkAndImportsIt()
        {
            var data = Data(_ops.Create(P("{\"name\":\"Hero\",\"path\":\"Scripts\"}")));

            var bytes = File.ReadAllBytes(Path.Combine(_assets, "Scripts", "Hero.cs"));
            CollectionAssert.AreNotEqual(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3));
            StringAssert.StartsWith("using UnityEngine;", File.ReadAllText(Path.Combine(_assets, "Scripts", "Hero.cs")));
            Assert.AreEqual("mcpforunity://path/Assets/Scripts/Hero.cs", (string)data["uri"]);
            Assert.AreEqual(false, (bool)data["scheduledRefresh"]);
            CollectionAssert.AreEqual(new[] { "folder Assets/Scripts", "import Assets/Scripts/Hero.cs" }, _store.Calls);
            Assert.IsFalse(File.Exists(Path.Combine(_assets, "Scripts", "Hero.cs.tmp")));
        }

        [Test]
        public void CreateWritesTheContentsItIsGiven()
        {
            Data(_ops.Create(P("{\"name\":\"Plain\",\"path\":\"Assets/Code\",\"contents\":\"public class Plain { }\"}")));

            Assert.AreEqual("public class Plain { }", File.ReadAllText(Path.Combine(_assets, "Code", "Plain.cs")));
        }

        [Test]
        public void CreateUsesTheScriptTypeAndNamespaceOfTheTemplate()
        {
            Data(_ops.Create(P("{\"name\":\"Mover\",\"scriptType\":\"MonoBehaviour\",\"namespace\":\"Game.Core\"}")));

            var text = File.ReadAllText(Path.Combine(_assets, "Scripts", "Mover.cs"));
            StringAssert.Contains("namespace Game.Core", text);
            StringAssert.Contains("public class Mover : MonoBehaviour", text);
        }

        [Test]
        public void CreateRefusesAnExistingScriptAndContentsWhoseBracesDoNotPairUp()
        {
            Write("Scripts/Taken.cs", "class Taken { }");

            var taken = _ops.Create(P("{\"name\":\"Taken\"}"));
            var broken = _ops.Create(P("{\"name\":\"Broken\",\"contents\":\"class Broken { void M() { }\"}"));

            StringAssert.Contains("already exists", taken.Error);
            Assert.AreEqual("validation_failed", broken.Error);
            Assert.AreEqual("validation_failed", (string)broken.Data["status"]);
            StringAssert.Contains("Unbalanced delimiter", (string)broken.Data["diagnostics"][0]);
            Assert.IsFalse(File.Exists(Path.Combine(_assets, "Scripts", "Broken.cs")));
            CollectionAssert.IsEmpty(_store.Calls);
        }

        [Test]
        public void ANameThatIsNotAnIdentifierAndAPathOutsideAssetsAreRefused()
        {
            StringAssert.Contains("Invalid script name", _ops.Create(P("{\"name\":\"1Bad\"}")).Error);
            StringAssert.Contains("Invalid script name", _ops.Create(P("{\"name\":\"A.B\"}")).Error);
            StringAssert.Contains("'name' is required", _ops.Create(new JObject()).Error);
            StringAssert.Contains("must be within 'Assets/'", _ops.Create(P("{\"name\":\"Out\",\"path\":\"../Elsewhere\"}")).Error);
            StringAssert.Contains("must be within 'Assets/'", _ops.Create(P("{\"name\":\"Out\",\"path\":\"Assets/../../Elsewhere\"}")).Error);
            Assert.IsFalse(Directory.Exists(Path.Combine(_project, "Elsewhere")));
        }

        [Test]
        public void APathNamingTheFileMeansItsFolder()
        {
            Data(_ops.Create(P("{\"name\":\"Named\",\"path\":\"Assets/Deep/Folder/Named.cs\"}")));

            Assert.IsTrue(File.Exists(Path.Combine(_assets, "Deep", "Folder", "Named.cs")));
        }

        // ---- read ----

        [Test]
        public void ReadAnswersTheContentsAndTheUri()
        {
            Write("Scripts/Reader.cs", "class Reader { }\n");

            var data = Data(_ops.Read(P("{\"name\":\"Reader\"}")));

            CollectionAssert.AreEqual(new[] { "uri", "path", "contents", "encodedContents", "contentsEncoded" }, data.Properties().Select(p => p.Name));
            Assert.AreEqual("Assets/Scripts/Reader.cs", (string)data["path"]);
            Assert.AreEqual("class Reader { }\n", (string)data["contents"]);
            Assert.AreEqual(JTokenType.Null, data["encodedContents"].Type);
            Assert.IsFalse((bool)data["contentsEncoded"]);
        }

        [Test]
        public void ReadOfALargeFileAlsoCarriesItBase64Encoded()
        {
            var big = "// " + new string('x', ScriptOps.LargeContents) + "\n";
            Write("Scripts/Big.cs", big);

            var data = Data(_ops.Read(P("{\"name\":\"Big\"}")));

            Assert.IsTrue((bool)data["contentsEncoded"]);
            Assert.AreEqual(big, System.Text.Encoding.UTF8.GetString(Convert.FromBase64String((string)data["encodedContents"])));
        }

        [Test]
        public void ReadOfAMissingScriptNamesIt()
        {
            Assert.AreEqual("Script not found at 'Assets/Scripts/Nope.cs'.", _ops.Read(P("{\"name\":\"Nope\"}")).Error);
        }

        // ---- sha ----

        [Test]
        public void ShaIsTheSha256OfTheFileBytesWithItsLengthAndModifiedTime()
        {
            Write("Scripts/Hashed.cs", "abc");

            var data = Data(_ops.Sha(P("{\"name\":\"Hashed\"}")));

            CollectionAssert.AreEqual(new[] { "uri", "path", "sha256", "lengthBytes", "lastModifiedUtc" }, data.Properties().Select(p => p.Name));
            Assert.AreEqual("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", (string)data["sha256"]);
            Assert.AreEqual(3, (long)data["lengthBytes"]);
            StringAssert.EndsWith("Z", (string)data["lastModifiedUtc"]);
        }

        [Test]
        public void ShaCountsTheBytesOfTheFileNotTheCharacters()
        {
            Write("Scripts/Wide.cs", "// éé");

            Assert.AreEqual(File.ReadAllBytes(Path.Combine(_assets, "Scripts", "Wide.cs")).Length, (long)Data(_ops.Sha(P("{\"name\":\"Wide\"}")))["lengthBytes"]);
        }

        // ---- delete ----

        [Test]
        public void DeleteTrashesTheScriptAndSaysSo()
        {
            var full = Write("Scripts/Old.cs", "class Old { }");

            var result = _ops.Delete(P("{\"name\":\"Old\"}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.IsTrue((bool)result.Data["deleted"]);
            Assert.IsFalse(File.Exists(full));
            CollectionAssert.AreEqual(new[] { "trash Assets/Scripts/Old.cs" }, _store.Calls);
        }

        [Test]
        public void DeleteOfAMissingScriptAndOfOneThatCannotBeTrashedFail()
        {
            Write("Scripts/Locked.cs", "class Locked { }");
            _store.TrashSucceeds = false;

            StringAssert.Contains("Cannot delete", _ops.Delete(P("{\"name\":\"Nope\"}")).Error);
            StringAssert.Contains("locked or in use", _ops.Delete(P("{\"name\":\"Locked\"}")).Error);
            Assert.IsTrue(File.Exists(Path.Combine(_assets, "Scripts", "Locked.cs")));
        }

        // ---- validate ----

        [Test]
        public void ValidateOfACleanScriptAnswersNoDiagnostics()
        {
            Write("Scripts/Clean.cs", "class Clean { }");

            var result = _ops.Validate(P("{\"name\":\"Clean\"}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("[]", result.Data["diagnostics"].ToString(Newtonsoft.Json.Formatting.None));
            Assert.AreEqual(new[] { "class Clean { }" }, _compiled);
        }

        [Test]
        public void ValidateReportsUnbalancedDelimitersWithoutStartingTheCompiler()
        {
            Write("Scripts/Open.cs", "class Open {\n  void M() {\n}\n");

            var result = _ops.Validate(P("{\"name\":\"Open\"}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("Validation failed.", result.Error);
            var diagnostic = (JObject)result.Data["diagnostics"][0];
            CollectionAssert.AreEqual(new[] { "line", "col", "severity", "message" }, diagnostic.Properties().Select(p => p.Name));
            Assert.AreEqual("error", (string)diagnostic["severity"]);
            Assert.AreEqual(4, (int)diagnostic["line"]);
            StringAssert.Contains("expected '}'", (string)diagnostic["message"]);
            CollectionAssert.IsEmpty(_compiled);
        }

        [Test]
        public void ValidateTurnsTheCompilersErrorsIntoDiagnostics()
        {
            Write("Scripts/Wrong.cs", "class Wrong { int x = \"s\"; }");
            _compilerSays = new[] { new ScriptDiagnostic(1, ScriptDiagnostic.Error, "CS0029: cannot convert") };

            var result = _ops.Validate(P("{\"name\":\"Wrong\"}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("CS0029: cannot convert", (string)result.Data["diagnostics"][0]["message"]);
        }

        [Test]
        public void ValidateAtLevelBasicLooksOnlyAtDelimiters()
        {
            Write("Scripts/Shallow.cs", "class Shallow { int x = \"s\"; }");
            _compilerSays = new[] { new ScriptDiagnostic(1, ScriptDiagnostic.Error, "never asked") };

            var result = _ops.Validate(P("{\"name\":\"Shallow\",\"level\":\"basic\"}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            CollectionAssert.IsEmpty(_compiled);
        }

        [Test]
        public void ValidateOfAMissingScriptNamesIt()
        {
            StringAssert.Contains("Script not found", _ops.Validate(P("{\"name\":\"Nope\"}")).Error);
        }
    }
}
