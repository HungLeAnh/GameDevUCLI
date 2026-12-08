using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>`gfx stats-*`: rendering counters, the counter catalogue of a category and memory totals.</summary>
    public class RenderStatsOpsTests
    {
        private static JObject P(string json) => JObject.Parse(json);

        private static JObject Data(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (JObject)result.Data;
        }

        [Test]
        public void GetReportsEveryRenderingCounterInOrder()
        {
            var data = Data(RenderStatsOps.Get(new JObject()));

            CollectionAssert.AreEqual(
                new[] { "draw_calls", "batches", "set_pass_calls", "triangles", "vertices", "dynamic_batches", "dynamic_batched_draw_calls",
                    "static_batches", "static_batched_draw_calls", "instanced_batches", "instanced_batched_draw_calls", "shadow_casters",
                    "render_textures", "render_textures_bytes", "used_textures", "used_textures_bytes", "render_target_changes",
                    "visible_skinned_meshes" },
                data.Properties().Select(p => p.Name).ToArray());
            Assert.IsTrue(data.Properties().All(p => p.Value.Type == JTokenType.Integer && (long)p.Value >= 0));
        }

        [Test]
        public void ListCountersOfTheMemoryCategoryIsSortedAndInThatCategory()
        {
            var counters = (JArray)Data(RenderStatsOps.ListCounters(P("{\"category\":\"memory\"}")))["counters"];

            Assert.Greater(counters.Count, 0);
            Assert.IsTrue(counters.All(c => (string)c["category"] == "Memory"));
            CollectionAssert.AreEqual(new[] { "name", "category", "unit" }, ((JObject)counters[0]).Properties().Select(p => p.Name).ToArray());
            var names = counters.Select(c => (string)c["name"]).ToList();
            CollectionAssert.AreEqual(names.OrderBy(n => n, System.StringComparer.CurrentCulture).ToList(), names);
            CollectionAssert.Contains(names, "Total Used Memory");
        }

        [Test]
        public void ListCountersNamesAnUnknownCategory()
        {
            var result = RenderStatsOps.ListCounters(P("{\"category\":\"Weather\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Weather", result.Error);
        }

        [Test]
        public void GetMemoryReportsMegabytesRoundedToTwoPlaces()
        {
            var data = Data(RenderStatsOps.GetMemory(new JObject()));

            CollectionAssert.AreEqual(
                new[] { "totalAllocatedMB", "totalReservedMB", "totalUnusedReservedMB", "monoUsedMB", "monoHeapMB", "graphicsDriverMB" },
                data.Properties().Select(p => p.Name).ToArray());
            foreach (var value in data.Properties().Select(p => (double)p.Value))
            {
                Assert.GreaterOrEqual(value, 0);
                Assert.AreEqual(System.Math.Round(value, 2), value);
            }
        }

        [Test]
        public void SetSceneDebugNeedsAKnownMode()
        {
            var missing = RenderStatsOps.SetSceneDebug(new JObject());
            var unknown = RenderStatsOps.SetSceneDebug(P("{\"mode\":\"Psychedelic\"}"));

            StringAssert.Contains("'mode'", missing.Error);
            StringAssert.Contains("Psychedelic", unknown.Error);
        }
    }
}
