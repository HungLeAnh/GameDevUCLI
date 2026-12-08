using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// `refresh` (keys `mode` if_dirty|force, `scope` all|assets|scripts, `compile` none|request): refreshes the asset
    /// database and may request a script compile, then answers right away with the data the refresh golden shows
    /// (`ucli refresh --wait` waits on the client through `status`). Run here against a recording editor seam.
    /// </summary>
    public class RefreshOpsTests
    {
        private sealed class RecordingEditor : IRefreshEditor
        {
            public readonly List<string> Calls = new List<string>();
            public bool IsCompiling { get; set; }
            public bool IsUpdating { get; set; }
            public bool TestsRunning { get; set; }

            public void Refresh(bool force) => Calls.Add(force ? "refresh(force)" : "refresh");
            public void RequestScriptCompilation() => Calls.Add("compile");
        }

        private RecordingEditor _editor;

        [SetUp]
        public void NewEditor() => _editor = new RecordingEditor();

        private UcliToolResult Refresh(JObject parameters) => RefreshOps.Run(parameters, _editor);

        [Test]
        public void ADefaultRefreshRefreshesTheAssetsAndAnswersTheGoldensData()
        {
            var result = Refresh(new JObject());

            Assert.IsTrue(result.IsSuccess, result.Error);
            CollectionAssert.AreEqual(new[] { "refresh" }, _editor.Calls);
            Assert.AreEqual(
                "{\"refresh_triggered\":true,\"compile_requested\":false,\"resulting_state\":\"idle\"," +
                "\"hint\":\"If Unity enters compilation/domain reload, poll the mcpforunity://editor/state resource until data.advice.ready_for_tools is true.\"}",
                result.Data.ToString(Formatting.None));
            Assert.AreEqual("Refresh requested.", result.Message);
        }

        [Test]
        public void ForceModeForcesTheRefresh()
        {
            Refresh(new JObject { ["mode"] = "force" });

            CollectionAssert.AreEqual(new[] { "refresh(force)" }, _editor.Calls);
        }

        [Test]
        public void CompileRequestAsksForAScriptCompileAfterTheRefresh()
        {
            var result = Refresh(new JObject { ["compile"] = "request" });

            CollectionAssert.AreEqual(new[] { "refresh", "compile" }, _editor.Calls);
            Assert.IsTrue((bool)result.Data["compile_requested"]);
        }

        [Test]
        public void ScriptsScopeSkipsTheAssetRefresh()
        {
            var result = Refresh(new JObject { ["scope"] = "scripts", ["compile"] = "request" });

            CollectionAssert.AreEqual(new[] { "compile" }, _editor.Calls);
            Assert.IsFalse((bool)result.Data["refresh_triggered"]);
        }

        [Test]
        public void TheResultingStateSaysCompilingOrAssetImportWhileTheEditorIsBusy()
        {
            _editor.IsUpdating = true;
            Assert.AreEqual("asset_import", (string)Refresh(new JObject()).Data["resulting_state"]);

            _editor.IsCompiling = true;
            Assert.AreEqual("compiling", (string)Refresh(new JObject()).Data["resulting_state"]);
        }

        [TestCase("mode", "always", "unknown mode 'always' (if_dirty|force)")]
        [TestCase("scope", "everything", "unknown scope 'everything' (all|assets|scripts)")]
        [TestCase("compile", "now", "unknown compile 'now' (none|request)")]
        public void AnUnknownValueIsRefusedNamingTheKeyAndTheAllowedValues(string key, string value, string error)
        {
            var result = Refresh(new JObject { [key] = value });

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual(error, result.Error);
            CollectionAssert.IsEmpty(_editor.Calls);
        }

        [Test]
        public void ARefreshWhileTestsRunIsRefusedWithARetryHint()
        {
            _editor.TestsRunning = true;

            var result = Refresh(new JObject());

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("tests_running", result.Error);
            Assert.AreEqual("{\"reason\":\"tests_running\",\"retry_after_ms\":5000}", result.Data.ToString(Formatting.None));
            CollectionAssert.IsEmpty(_editor.Calls);
        }
    }
}
