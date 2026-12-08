using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// `gfx pipeline-get-info|get-settings|set-settings` on a real URP asset: the disposable copy <see cref="UrpTestBase"/> makes
    /// current, so the project's shipped asset is never written. Inconclusive without URP. Property names and setters follow the
    /// URP 17.6 UniversalRenderPipelineAsset (renderScale, shadowDistance, shadowCascadeCount, msaaSampleCount,
    /// maxAdditionalLightsCount have public setters; supportsSoftShadows has an internal one).
    /// </summary>
    public class PipelineUrpOpsTests : UrpTestBase
    {
        private static JObject P(string json) => JObject.Parse(json);

        private static object Read(object asset, string property) =>
            asset.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance).GetValue(asset);

        [Test]
        public void GetInfoNamesTheUniversalPipelineAndItsAsset()
        {
            var result = PipelineOps.GetInfo(new JObject());

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("Universal", (string)result.Data["pipeline"]);
            Assert.AreEqual("Universal (URP)", (string)result.Data["pipelineName"]);
            Assert.IsTrue((bool)result.Data["hasVolumeSystem"]);
            Assert.AreEqual("UniversalRenderPipelineAsset", (string)result.Data["pipelineAssetType"]);
            Assert.AreEqual(Pipeline.name, (string)result.Data["pipelineAsset"]);
            Assert.AreEqual(TempFolder + "/UcliPipeline.asset", (string)result.Data["pipelineAssetPath"]);
            var settings = (JObject)result.Data["settings"];
            foreach (var key in new[] { "renderScale", "supportsHDR", "msaaSampleCount", "shadowDistance", "shadowCascadeCount", "maxAdditionalLightsCount" })
            {
                Assert.IsNotNull(settings.Property(key), key);
            }
            Assert.AreEqual((float)Read(Pipeline, "renderScale"), (float)settings["renderScale"], 1e-5f);
        }

        [Test]
        public void GetSettingsReportsTheAssetItsPropertiesAndTheSerializedFields()
        {
            var result = PipelineOps.GetSettings(new JObject());

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(TempFolder + "/UcliPipeline.asset", (string)result.Data["assetPath"]);
            Assert.AreEqual("UniversalRenderPipelineAsset", (string)result.Data["assetType"]);
            var settings = (JObject)result.Data["settings"];
            Assert.IsNotNull(settings.Property("colorGradingMode"));
            Assert.IsNotNull(settings.Property("colorGradingLutSize"));
            var serialized = (JObject)settings["_serialized"];
            Assert.IsNotNull(serialized, "the serialized fields are missing");
            Assert.AreEqual(0, (int)serialized["m_DefaultRendererIndex"]);
        }

        [Test]
        public void SetSettingsWritesPublicPropertiesAndListsWhatItCouldNotSet()
        {
            var result = PipelineOps.SetSettings(P("{\"settings\":{\"renderScale\":0.8,\"shadowDistance\":42,\"shadowCascadeCount\":3,"
                + "\"msaaSampleCount\":4,\"maxAdditionalLightsCount\":2,\"noSuchSetting\":1}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            CollectionAssert.AreEquivalent(new[] { "renderScale", "shadowDistance", "shadowCascadeCount", "msaaSampleCount", "maxAdditionalLightsCount" },
                result.Data["changed"].Select(t => (string)t).ToArray());
            CollectionAssert.AreEqual(new[] { "noSuchSetting" }, result.Data["failed"].Select(t => (string)t).ToArray());
            StringAssert.Contains("Failed: noSuchSetting", result.Message);
            Assert.AreEqual(0.8f, (float)Read(Pipeline, "renderScale"), 1e-5f);
            Assert.AreEqual(42f, (float)Read(Pipeline, "shadowDistance"), 1e-5f);
            Assert.AreEqual(3, (int)Read(Pipeline, "shadowCascadeCount"));
            Assert.AreEqual(4, (int)Read(Pipeline, "msaaSampleCount"));
            Assert.AreEqual(2, (int)Read(Pipeline, "maxAdditionalLightsCount"));
        }

        [Test]
        public void SetSettingsWritesASerializedFieldByItsMName()
        {
            var result = PipelineOps.SetSettings(P("{\"settings\":{\"m_RequireDepthTexture\":true}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            CollectionAssert.AreEqual(new[] { "m_RequireDepthTexture" }, result.Data["changed"].Select(t => (string)t).ToArray());
            Assert.IsTrue((bool)Read(Pipeline, "supportsCameraDepthTexture"));
        }

        [Test]
        public void SetSettingsSavesTheAssetItEdited()
        {
            Assert.AreSame(Pipeline, QualitySettings.renderPipeline, "the disposable asset is not the current pipeline");

            PipelineOps.SetSettings(P("{\"settings\":{\"renderScale\":0.7}}"));

            Assert.IsFalse(EditorUtility.IsDirty(Pipeline), "the asset was not saved");
        }
    }
}
