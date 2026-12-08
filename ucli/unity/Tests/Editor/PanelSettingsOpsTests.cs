using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine.UIElements;

namespace Ucli.Tests
{
    /// <summary>`uitk create-panel-settings|update-panel-settings`.</summary>
    public class PanelSettingsOpsTests : TempAssetTestBase
    {
        [Test]
        public void CreateMakesAnAssetAndAppliesTheGivenSettings()
        {
            var path = $"{TempFolder}/P1.asset";

            var result = PanelSettingsOps.Create(JObject.Parse($"{{\"path\":\"{path}\",\"settings\":{{\"sortingOrder\":4,\"scaleMode\":\"ScaleWithScreenSize\"}}}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            CollectionAssert.AreEquivalent(new[] { "sortingOrder", "scaleMode" }, result.Data["applied"].Select(t => (string)t));
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(path);
            Assert.AreEqual(4, settings.sortingOrder);
            Assert.AreEqual(PanelScaleMode.ScaleWithScreenSize, settings.scaleMode);
        }

        [Test]
        public void CreatingSavesOnlyItsOwnAssetNotOtherUnsavedOnes()
        {
            var otherPath = $"{TempFolder}/Other.mat";
            var other = new UnityEngine.Material(UnityEngine.Shader.Find("Hidden/InternalErrorShader"));
            UnityEditor.AssetDatabase.CreateAsset(other, otherPath);
            other.renderQueue = 2999;
            UnityEditor.EditorUtility.SetDirty(other);

            var result = PanelSettingsOps.Create(new JObject { ["path"] = $"{TempFolder}/Saved.asset" });

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.IsTrue(UnityEditor.EditorUtility.IsDirty(other), "an unrelated dirty asset was saved");
        }

        [Test]
        public void CreateAddsTheAssetExtensionAndRefusesAnExistingAsset()
        {
            var result = PanelSettingsOps.Create(JObject.Parse($"{{\"path\":\"{TempFolder}/P2\"}}"));
            var again = PanelSettingsOps.Create(JObject.Parse($"{{\"path\":\"{TempFolder}/P2.asset\"}}"));

            Assert.AreEqual($"{TempFolder}/P2.asset", (string)result.Data["path"]);
            Assert.AreEqual(0, ((JArray)result.Data["applied"]).Count);
            StringAssert.StartsWith("PanelSettings already exists", again.Error);
        }

        [Test]
        public void UpdateReportsWhatItAppliedAndFailsWhenNothingMatched()
        {
            var path = $"{TempFolder}/P3.asset";
            PanelSettingsOps.Create(JObject.Parse($"{{\"path\":\"{path}\"}}"));

            var done = PanelSettingsOps.Update(JObject.Parse($"{{\"path\":\"{path}\",\"settings\":{{\"sorting_order\":2}}}}"));
            var none = PanelSettingsOps.Update(JObject.Parse($"{{\"path\":\"{path}\",\"settings\":{{\"bogus\":2}}}}"));
            var empty = PanelSettingsOps.Update(JObject.Parse($"{{\"path\":\"{path}\"}}"));

            Assert.AreEqual("sortingOrder", (string)done.Data["applied"][0]);
            Assert.AreEqual("No recognised properties were applied. Check the key names.", none.Error);
            StringAssert.StartsWith("'settings' dict is required", empty.Error);
        }
    }
}
