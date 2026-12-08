using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditorInternal;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`tag list|add|remove` and `layer list|add|remove`.</summary>
    public class TagLayerOpsTests
    {
        private const string Tag = "UcliTestTag";
        private const string Layer = "UcliTestLayer";

        private static JObject P(string json) => JObject.Parse(json);

        [SetUp]
        [TearDown]
        public void LeaveNoTagOrLayerBehind()
        {
            if (InternalEditorUtility.tags.Contains(Tag)) TagLayerOps.TagRemove(P("{\"tagName\":\"" + Tag + "\"}"));
            if (Enumerable.Range(0, 32).Any(i => LayerMask.LayerToName(i) == Layer)) TagLayerOps.LayerRemove(P("{\"layerName\":\"" + Layer + "\"}"));
        }

        [Test]
        public void TagListIsTheProjectsTagsInTheEditorsOrder()
        {
            var result = TagLayerOps.TagList(new JObject());

            CollectionAssert.AreEqual(InternalEditorUtility.tags, ((JArray)result.Data).Select(t => (string)t).ToArray());
            Assert.AreEqual("Untagged", (string)result.Data[0]);
        }

        [Test]
        public void TagAddAndRemoveRoundTrip()
        {
            var added = TagLayerOps.TagAdd(P("{\"tagName\":\"" + Tag + "\"}"));
            Assert.IsTrue(added.IsSuccess, added.Error);
            Assert.AreEqual("Tag '" + Tag + "' added successfully.", added.Message);
            CollectionAssert.Contains(InternalEditorUtility.tags, Tag);

            var removed = TagLayerOps.TagRemove(P("{\"tagName\":\"" + Tag + "\"}"));
            Assert.IsTrue(removed.IsSuccess, removed.Error);
            Assert.AreEqual("Tag '" + Tag + "' removed successfully.", removed.Message);
            CollectionAssert.DoesNotContain(InternalEditorUtility.tags, Tag);
        }

        [Test]
        public void ATagThatExistsCannotBeAddedAgainAndOneThatDoesNotCannotBeRemoved()
        {
            Assert.AreEqual("Tag 'Respawn' already exists.", TagLayerOps.TagAdd(P("{\"tagName\":\"Respawn\"}")).Error);
            Assert.AreEqual("Tag 'UcliNoSuchTag' does not exist.", TagLayerOps.TagRemove(P("{\"tagName\":\"UcliNoSuchTag\"}")).Error);
            StringAssert.Contains("Untagged", TagLayerOps.TagRemove(P("{\"tagName\":\"Untagged\"}")).Error);
        }

        [Test]
        public void ABlankTagNameIsAnError()
        {
            Assert.IsFalse(TagLayerOps.TagAdd(P("{\"tagName\":\"  \"}")).IsSuccess);
            Assert.IsFalse(TagLayerOps.TagAdd(new JObject()).IsSuccess);
        }

        [Test]
        public void LayerListMapsSlotNumbersToNamesForNamedLayersOnly()
        {
            var data = (JObject)TagLayerOps.LayerList(new JObject()).Data;

            Assert.AreEqual("Default", (string)data["0"]);
            Assert.AreEqual("UI", (string)data["5"]);
            Assert.IsNull(data["3"]);
        }

        [Test]
        public void LayerAddUsesTheFirstFreeUserSlotAndRemoveFreesIt()
        {
            var added = TagLayerOps.LayerAdd(P("{\"layerName\":\"" + Layer + "\"}"));
            Assert.IsTrue(added.IsSuccess, added.Error);
            var slot = Enumerable.Range(0, 32).First(i => LayerMask.LayerToName(i) == Layer);
            Assert.GreaterOrEqual(slot, 8);
            Assert.AreEqual("Layer '" + Layer + "' added successfully to slot " + slot + ".", added.Message);

            var removed = TagLayerOps.LayerRemove(P("{\"layerName\":\"" + Layer + "\"}"));
            Assert.IsTrue(removed.IsSuccess, removed.Error);
            Assert.AreEqual("Layer '" + Layer + "' (slot " + slot + ") removed successfully.", removed.Message);
        }

        [Test]
        public void LayerErrorsNameTheLayer()
        {
            StringAssert.Contains("already exists", TagLayerOps.LayerAdd(P("{\"layerName\":\"Water\"}")).Error);
            StringAssert.Contains("UcliNoSuchLayer", TagLayerOps.LayerRemove(P("{\"layerName\":\"UcliNoSuchLayer\"}")).Error);
        }

        [Test]
        public void TheFirstFreeUserSlotIsTheLowestEmptyOneFromEight()
        {
            var names = new string[32];
            names[8] = "A";
            names[10] = "B";

            Assert.AreEqual(9, TagLayerOps.FirstFreeUserSlot(names));
            for (var i = 8; i < 32; i++) names[i] = "x" + i;
            Assert.AreEqual(-1, TagLayerOps.FirstFreeUserSlot(names));
        }
    }
}
