using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ucli.Tests
{
    /// <summary>
    /// `gfx pipeline-*` and the pipeline gate of the volume and renderer-feature commands. The project these tests run in
    /// uses the Built-in pipeline (the URP paths are checked by the dailycooking goldens), so the Built-in cases are
    /// asserted and the rest is skipped elsewhere.
    /// </summary>
    public class PipelineOpsTests
    {
        private const string QualitySettingsFile = "ProjectSettings/QualitySettings.asset";

        private static JObject P(string json) => JObject.Parse(json);

        private static void AssumeBuiltIn() =>
            Assume.That(GraphicsSettings.currentRenderPipeline, Is.Null, "the project uses a scriptable render pipeline");

        [TestCase(null, PipelineKind.BuiltIn)]
        [TestCase("UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset", PipelineKind.Universal)]
        [TestCase("UnityEngine.Rendering.HighDefinition.HDRenderPipelineAsset", PipelineKind.HighDefinition)]
        [TestCase("My.Studio.CustomPipelineAsset", PipelineKind.Custom)]
        public void ThePipelineKindComesFromTheAssetTypeName(string assetType, PipelineKind expected)
        {
            Assert.AreEqual(expected, RenderPipelines.KindOf(assetType));
        }

        [Test]
        public void EachPipelineHasTheNameTheRepliesUse()
        {
            Assert.AreEqual("Built-in", RenderPipelines.DisplayName(PipelineKind.BuiltIn));
            Assert.AreEqual("Universal (URP)", RenderPipelines.DisplayName(PipelineKind.Universal));
            Assert.AreEqual("High Definition (HDRP)", RenderPipelines.DisplayName(PipelineKind.HighDefinition));
            Assert.AreEqual("Custom", RenderPipelines.DisplayName(PipelineKind.Custom));
        }

        [Test]
        public void GetInfoOnTheBuiltInPipelineListsTheQualityLevelsAndNoAsset()
        {
            AssumeBuiltIn();

            var result = PipelineOps.GetInfo(new JObject());

            Assert.IsTrue(result.IsSuccess, result.Error);
            var data = (JObject)result.Data;
            CollectionAssert.AreEqual(
                new[] { "pipeline", "pipelineName", "qualityLevel", "qualityLevelName", "qualityLevels", "colorSpace", "hasVolumeSystem" },
                data.Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual("BuiltIn", (string)data["pipeline"]);
            Assert.AreEqual("Built-in", (string)data["pipelineName"]);
            Assert.AreEqual(QualitySettings.GetQualityLevel(), (int)data["qualityLevel"]);
            CollectionAssert.AreEqual(QualitySettings.names, data["qualityLevels"].Select(t => (string)t).ToArray());
            Assert.AreEqual(QualitySettings.activeColorSpace.ToString(), (string)data["colorSpace"]);
        }

        [Test]
        public void GetSettingsOnTheBuiltInPipelineFailsBecauseThereIsNoAsset()
        {
            AssumeBuiltIn();

            var result = PipelineOps.GetSettings(new JObject());

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("No render pipeline asset found (Built-in pipeline has no asset).", result.Error);
        }

        [Test]
        public void SetSettingsOnTheBuiltInPipelineFails()
        {
            AssumeBuiltIn();

            var result = PipelineOps.SetSettings(P("{\"settings\":{\"renderScale\":1}}"));

            Assert.IsFalse(result.IsSuccess);
        }

        [Test]
        public void SetQualityWithoutALevelNamesTheLevelsThereAre()
        {
            var result = PipelineOps.SetQuality(new JObject());

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("'level'", result.Error);
            StringAssert.Contains(QualitySettings.names[0], result.Error);
        }

        [Test]
        public void SetQualityRefusesALevelThatDoesNotExist()
        {
            var result = PipelineOps.SetQuality(P("{\"level\":\"No Such Level\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Invalid quality level", result.Error);
        }

        [Test]
        public void SetQualityByNameSetsThatLevel()
        {
            var original = QualitySettings.GetQualityLevel();
            var names = QualitySettings.names;
            if (names.Length < 2) Assert.Ignore("the project has one quality level: switching to a different level cannot be tested");
            var target = (original + 1) % names.Length;
            var fileBefore = File.ReadAllBytes(QualitySettingsFile);
            var settings = AssetDatabase.LoadAllAssetsAtPath(QualitySettingsFile)[0];
            var wasDirty = EditorUtility.IsDirty(settings);
            try
            {
                var result = PipelineOps.SetQuality(P($"{{\"level\":\"{names[target].ToUpperInvariant()}\"}}"));

                Assert.IsTrue(result.IsSuccess, result.Error);
                Assert.AreEqual(target, QualitySettings.GetQualityLevel(), "the level did not change: the call was a no-op");
                Assert.AreEqual(target, (int)result.Data["level"]);
                Assert.AreEqual(names[target], (string)result.Data["name"]);
                CollectionAssert.AreEqual(names, result.Data["allLevels"].Select(t => (string)t).ToArray());
            }
            finally
            {
                QualitySettings.SetQualityLevel(original, true);
                if (!wasDirty) EditorUtility.ClearDirty(settings);
            }
            Assert.AreEqual(original, QualitySettings.GetQualityLevel());
            Assert.AreEqual(wasDirty, EditorUtility.IsDirty(settings),
                "the switch left QualitySettings dirty: the next save re-serialises the project's file");
            CollectionAssert.AreEqual(fileBefore, File.ReadAllBytes(QualitySettingsFile), QualitySettingsFile + " changed on disk");
        }

        [TestCase("gfx.volume-create")]
        [TestCase("gfx.volume-add-effect")]
        [TestCase("gfx.volume-list-effects")]
        [TestCase("gfx.volume-create-profile")]
        public void VolumeCommandsAreNotSupportedOnTheBuiltInPipeline(string wireType)
        {
            AssumeBuiltIn();

            var result = Run(wireType, P("{\"target\":\"X\",\"effect\":\"Bloom\",\"path\":\"Assets/__ucli_live/P.asset\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("not supported on Built-in", result.Error);
        }

        [TestCase("gfx.feature-list")]
        [TestCase("gfx.feature-add")]
        [TestCase("gfx.feature-toggle")]
        [TestCase("gfx.feature-reorder")]
        public void RendererFeatureCommandsAreNotSupportedOnTheBuiltInPipeline(string wireType)
        {
            AssumeBuiltIn();

            var result = Run(wireType, P("{\"type\":\"RenderObjects\",\"index\":0,\"order\":[0]}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("not supported on Built-in", result.Error);
        }

        [Test]
        public void EveryGfxAndProfWireTypeIsRegistered()
        {
            var table = new Ucli.Editor.Bridge.BridgeToolTable();
            GraphicsTools.Register(table);
            ProfilerTools.Register(table);

            var types = table.Entries.Select(e => e.WireType).ToArray();

            Assert.AreEqual(39, types.Count(t => t.StartsWith("gfx.")));
            Assert.AreEqual(13, types.Count(t => t.StartsWith("prof.")));
            var pending = table.Entries.Where(e => e.Pending).Select(e => e.WireType).OrderBy(t => t).ToArray();
            CollectionAssert.AreEqual(new[] { "gfx.bake-start", "gfx.bake-status", "prof.get-counters", "prof.memory-take-snapshot" }, pending);
        }

        [Test]
        public void ASettingWithoutASetterIsWrittenToItsAliasedFieldAndPropertyWritesSurviveTheFieldWrites()
        {
            var asset = ScriptableObject.CreateInstance<PipelineSettingsFixture>();
            try
            {
                var outcome = PipelineOps.Apply(asset, P("{\"renderScale\":0.5,\"supportsSoftShadows\":true,\"defaultRendererIndex\":2,\"noSuchSetting\":1}"));

                CollectionAssert.AreEqual(new[] { "renderScale", "supportsSoftShadows", "defaultRendererIndex", "noSuchSetting" }, outcome.Select(o => o.Key).ToArray());
                CollectionAssert.AreEqual(new[] { true, true, true, false }, outcome.Select(o => o.Value).ToArray());
                Assert.AreEqual(0.5f, asset.renderScale, "the field writes applied after it must not put the old value back");
                Assert.IsTrue(asset.supportsSoftShadows);
                Assert.AreEqual(2, asset.defaultRendererIndex);
            }
            finally
            {
                Object.DestroyImmediate(asset);
            }
        }

        private static UcliToolResult Run(string wireType, JObject parameters)
        {
            var table = new Ucli.Editor.Bridge.BridgeToolTable();
            GraphicsTools.Register(table);
            Assert.IsTrue(table.TryGet(wireType, out var entry), wireType);
            return entry.Handler(parameters);
        }
    }
}
