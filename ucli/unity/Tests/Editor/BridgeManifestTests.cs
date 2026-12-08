using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge;
using Ucli.Editor.Bridge.Tools;
using UnityEditor.PackageManager;

namespace Ucli.Tests
{
    /// <summary>`bridge.manifest` lists the tool table; tests/fixtures/bridge_manifest.json (read by the Python contract test) equals it.</summary>
    public class BridgeManifestTests
    {
        private static JArray ManifestOf(BridgeToolTable table, bool registerManifest = true)
        {
            if (registerManifest) BridgeManifest.Register(table);
            table.TryGet(BridgeManifest.WireType, out var entry);
            var result = entry.Handler(new JObject());
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (JArray)result.Data;
        }

        [Test]
        public void TheManifestListsEveryEntryWithItsSortedParamKeysAndPendingFlag()
        {
            var table = new BridgeToolTable();
            table.Register("b.second", p => UcliToolResult.Ok(), "z", "a");
            table.RegisterPending("a.first", p => UcliToolResult.Ok(), "x");

            var manifest = ManifestOf(table);

            Assert.AreEqual(
                "[{\"type\":\"a.first\",\"params\":[\"x\"],\"pending\":true}," +
                "{\"type\":\"b.second\",\"params\":[\"a\",\"z\"],\"pending\":false}," +
                "{\"type\":\"bridge.manifest\",\"params\":[],\"pending\":false}]",
                manifest.ToString(Newtonsoft.Json.Formatting.None));
        }

        [Test]
        public void OnlyABatchEntryAdvertisesItsCommandLimit()
        {
            var table = new BridgeToolTable();
            table.Register("plain", p => UcliToolResult.Ok(), "x");
            BatchTool.Register(table);

            var manifest = ManifestOf(table);

            var batch = manifest.Single(e => (string)e["type"] == BatchTool.WireType);
            Assert.AreEqual(BatchTool.MaxCommands, (int)batch["maxCommands"]);
            CollectionAssert.AreEqual(new[] { "type", "params", "pending", "maxCommands" }, ((JObject)batch).Properties().Select(p => p.Name));
            Assert.IsNull(manifest.Single(e => (string)e["type"] == "plain")["maxCommands"]);
        }

        [Test]
        public void TheManifestListsItself()
        {
            var manifest = ManifestOf(new BridgeToolTable());

            Assert.AreEqual(new[] { BridgeManifest.WireType }, manifest.Select(e => (string)e["type"]).ToArray());
        }

        [Test]
        public void TheCommittedFixtureEqualsTheTableTheEditorServes()
        {
            var package = PackageInfo.FindForAssembly(typeof(BridgeManifest).Assembly);
            var fixture = Path.GetFullPath(Path.Combine(package.resolvedPath, "..", "tests", "fixtures", "bridge_manifest.json"));
            if (!File.Exists(fixture)) Assert.Ignore($"no {fixture}: the package is not a checkout of the ucli repository");

            var served = ManifestOf(ToolCatalog.Build(), registerManifest: false);

            Assert.IsTrue(JToken.DeepEquals(JArray.Parse(File.ReadAllText(fixture)), served),
                "tests/fixtures/bridge_manifest.json differs from the tool table: run tools/write_manifest.py");
        }
    }
}
