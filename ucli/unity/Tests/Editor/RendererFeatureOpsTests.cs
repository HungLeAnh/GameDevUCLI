using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// `gfx feature-list|add|remove|configure|toggle|reorder` against URP's real renderer features (RenderObjects,
    /// ScreenSpaceAmbientOcclusion), on the disposable pipeline <see cref="UrpTestBase"/> makes current. Inconclusive without URP.
    /// URP facts these rely on (17.6 sources): ScriptableRendererData.rendererFeatures, `isActive` / `SetActive(bool)` on
    /// ScriptableRendererFeature, RenderObjects.settings.passTag, the renderer asset keeping its features as sub-assets.
    /// </summary>
    public class RendererFeatureOpsTests : UrpTestBase
    {
        private static JObject P(string json) => JObject.Parse(json);

        private static UcliToolResult Ok(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return result;
        }

        private JArray Features() => (JArray)Ok(RendererFeatureOps.List(new JObject())).Data["features"];

        private int IndexOf(string name) => (int)Features().First(f => (string)f["name"] == name)["index"];

        [Test]
        public void ListAnswersTheRendererAndItsFeatures()
        {
            var result = Ok(RendererFeatureOps.List(new JObject()));

            Assert.AreEqual(Renderer.name, (string)result.Data["rendererDataName"]);
            Assert.AreEqual($"Found {Features().Count} renderer feature(s).", result.Message);
        }

        [Test]
        public void AddCreatesTheFeatureAsASubAssetOfTheRendererAndListShowsItLast()
        {
            var before = Features().Count;

            var added = Ok(RendererFeatureOps.Add(P("{\"type\":\"RenderObjects\",\"name\":\"UcliObjects\"}")));

            Assert.AreEqual("RenderObjects", (string)added.Data["type"]);
            Assert.AreEqual("Added renderer feature 'UcliObjects' (RenderObjects).", added.Message);
            var features = Features();
            Assert.AreEqual(before + 1, features.Count);
            var last = features.Last();
            Assert.AreEqual("UcliObjects", (string)last["name"]);
            Assert.AreEqual("RenderObjects", (string)last["type"]);
            Assert.IsTrue((bool)last["isActive"]);
            var path = AssetDatabase.GetAssetPath(Renderer);
            Assert.IsTrue(AssetDatabase.LoadAllAssetsAtPath(path).Any(a => a != null && a.name == "UcliObjects"), "the feature is not a sub-asset of the renderer");
        }

        [Test]
        public void AddWithAnUnknownTypeListsTheTypesThereAre()
        {
            var result = RendererFeatureOps.Add(P("{\"type\":\"NoSuchFeature\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Feature type 'NoSuchFeature' not found. Available:", result.Error);
            StringAssert.Contains("RenderObjects", result.Error);
        }

        [Test]
        public void AddWithoutATypeSaysWhatIsNeeded()
        {
            var result = RendererFeatureOps.Add(new JObject());

            Assert.IsFalse(result.IsSuccess);
            StringAssert.StartsWith("'type' parameter required", result.Error);
        }

        [Test]
        public void ConfigureSetsAFeatureFieldDirectlyOrUnderSettings()
        {
            Ok(RendererFeatureOps.Add(P("{\"type\":\"RenderObjects\",\"name\":\"UcliObjects\"}")));

            var result = Ok(RendererFeatureOps.Configure(P("{\"name\":\"UcliObjects\",\"properties\":{\"passTag\":\"UcliPass\",\"noSuchField\":1}}")));

            CollectionAssert.AreEqual(new[] { "passTag" }, result.Data["changed"].Select(t => (string)t).ToArray());
            CollectionAssert.AreEqual(new[] { "noSuchField" }, result.Data["failed"].Select(t => (string)t).ToArray());
            var feature = AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(Renderer)).First(a => a != null && a.name == "UcliObjects");
            using (var serialized = new SerializedObject(feature))
            {
                Assert.AreEqual("UcliPass", serialized.FindProperty("settings.passTag").stringValue);
            }
        }

        [Test]
        public void ConfigureNeedsAPropertiesDictAndAKnownFeature()
        {
            Ok(RendererFeatureOps.Add(P("{\"type\":\"RenderObjects\",\"name\":\"UcliObjects\"}")));

            Assert.AreEqual("'properties' (or 'settings') dict is required.", RendererFeatureOps.Configure(P("{\"name\":\"UcliObjects\"}")).Error);
            StringAssert.StartsWith("Feature not found.", RendererFeatureOps.Configure(P("{\"name\":\"Nope\",\"properties\":{}}")).Error);
        }

        [Test]
        public void ToggleSwitchesTheFeatureOffAndOn()
        {
            Ok(RendererFeatureOps.Add(P("{\"type\":\"RenderObjects\",\"name\":\"UcliObjects\"}")));

            var off = Ok(RendererFeatureOps.Toggle(P("{\"name\":\"UcliObjects\",\"active\":false}")));
            var isOff = (bool)Features().First(f => (string)f["name"] == "UcliObjects")["isActive"];
            var on = Ok(RendererFeatureOps.Toggle(P("{\"name\":\"UcliObjects\"}")));
            var isOn = (bool)Features().First(f => (string)f["name"] == "UcliObjects")["isActive"];

            Assert.AreEqual("Feature 'UcliObjects' disabled.", off.Message);
            Assert.IsFalse(isOff);
            Assert.AreEqual("Feature 'UcliObjects' enabled.", on.Message);
            Assert.IsTrue(isOn);
        }

        [Test]
        public void RemoveTakesTheFeatureOutOfTheListAndTheAsset()
        {
            Ok(RendererFeatureOps.Add(P("{\"type\":\"RenderObjects\",\"name\":\"UcliObjects\"}")));
            var index = IndexOf("UcliObjects");
            var before = Features().Count;

            var removed = Ok(RendererFeatureOps.Remove(P("{\"name\":\"UcliObjects\"}")));

            Assert.AreEqual($"Removed renderer feature 'UcliObjects' at index {index}.", removed.Message);
            Assert.AreEqual(before - 1, Features().Count);
            Assert.IsFalse(Features().Any(f => (string)f["name"] == "UcliObjects"));
            var path = AssetDatabase.GetAssetPath(Renderer);
            Assert.IsFalse(AssetDatabase.LoadAllAssetsAtPath(path).Any(a => a != null && a.name == "UcliObjects"));
        }

        [Test]
        public void ReorderMovesTheFeaturesAndRejectsABadOrder()
        {
            Ok(RendererFeatureOps.Add(P("{\"type\":\"RenderObjects\",\"name\":\"UcliFirst\"}")));
            Ok(RendererFeatureOps.Add(P("{\"type\":\"RenderObjects\",\"name\":\"UcliSecond\"}")));
            var names = Features().Select(f => (string)f["name"]).ToList();
            var order = Enumerable.Range(0, names.Count).Reverse().ToArray();

            var reordered = Ok(RendererFeatureOps.Reorder(P("{\"order\":[" + string.Join(",", order) + "]}")));

            Assert.AreEqual($"Reordered {names.Count} renderer features.", reordered.Message);
            CollectionAssert.AreEqual(Enumerable.Reverse(names).ToArray(), Features().Select(f => (string)f["name"]).ToArray());
            StringAssert.Contains("must match feature count", RendererFeatureOps.Reorder(P("{\"order\":[0]}")).Error);
            StringAssert.Contains("each index exactly once", RendererFeatureOps.Reorder(P("{\"order\":[" + string.Join(",", Enumerable.Repeat(0, names.Count)) + "]}")).Error);
        }
    }
}
