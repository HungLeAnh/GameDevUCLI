using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;
using UnityEngine.UIElements;

namespace Ucli.Tests
{
    /// <summary>`uitk attach-ui-document|detach-ui-document|get-visual-tree|modify-visual-element`.</summary>
    public class UiDocumentOpsTests : TempAssetTestBase
    {
        private string uxml;
        private string panel;

        [SetUp]
        public void MakeUiAssets()
        {
            uxml = $"{TempFolder}/Doc.uxml";
            panel = $"{TempFolder}/Panel.asset";
            UiFileOps.Create(new JObject { ["path"] = uxml, ["contents"] = "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:Label name=\"title\" text=\"Hi\" /></ui:UXML>" });
            PanelSettingsOps.Create(new JObject { ["path"] = panel });
        }

        private UcliToolResult Attach() => UiDocumentOps.Attach(new JObject { ["target"] = "UcliTestRoot", ["source_asset"] = uxml, ["panel_settings"] = panel, ["sort_order"] = 3 });

        [Test]
        public void AttachAddsAUiDocumentWithTheAssets()
        {
            var result = Attach();

            Assert.IsTrue(result.IsSuccess, result.Error);
            var document = Root.GetComponent<UIDocument>();
            Assert.IsNotNull(document.visualTreeAsset);
            Assert.AreEqual(3, document.sortingOrder);
            Assert.AreEqual(panel, (string)result.Data["panelSettings"]);
        }

        [Test]
        public void AttachingAgainReusesTheDocumentAndItsChangeIsOneUndo()
        {
            Assert.IsTrue(Attach().IsSuccess);
            var document = Root.GetComponent<UIDocument>();
            document.sortingOrder = 1;
            UnityEditor.Undo.IncrementCurrentGroup();

            Assert.IsTrue(Attach().IsSuccess);
            Assert.AreEqual(1, Root.GetComponents<UIDocument>().Length);
            Assert.AreEqual(3, document.sortingOrder);
            UnityEditor.Undo.PerformUndo();

            Assert.AreEqual(1, document.sortingOrder, "the second attach was not recorded on the UIDocument");
        }

        [Test]
        public void AttachFailsForAMissingTargetOrAsset()
        {
            var noTarget = UiDocumentOps.Attach(new JObject { ["target"] = "NoSuchObject", ["source_asset"] = uxml });
            var noAsset = UiDocumentOps.Attach(new JObject { ["target"] = "UcliTestRoot", ["source_asset"] = $"{TempFolder}/None.uxml" });

            StringAssert.StartsWith("Could not find target GameObject", noTarget.Error);
            StringAssert.StartsWith("Could not load VisualTreeAsset", noAsset.Error);
        }

        [Test]
        public void DetachRemovesTheComponentAndNamesItsSource()
        {
            Attach();

            var result = UiDocumentOps.Detach(new JObject { ["target"] = "UcliTestRoot" });
            var again = UiDocumentOps.Detach(new JObject { ["target"] = "UcliTestRoot" });

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(uxml, (string)result.Data["removedSourceAsset"]);
            Assert.IsNull(Root.GetComponent<UIDocument>());
            StringAssert.Contains("has no UIDocument component", again.Error);
        }

        [Test]
        public void VisualTreeNeedsADocumentAndModifyNeedsAnElementName()
        {
            var none = UiDocumentOps.VisualTree(new JObject { ["target"] = "UcliTestRoot" });
            var name = UiDocumentOps.Modify(new JObject { ["target"] = "UcliTestRoot" });

            StringAssert.Contains("has no UIDocument component", none.Error);
            Assert.AreEqual("'element_name' parameter is required.", name.Error);
        }

        [Test]
        public void ModifyWithNothingToChangeFails()
        {
            Attach();

            var result = UiDocumentOps.Modify(new JObject { ["target"] = "UcliTestRoot", ["element_name"] = "title" });

            Assert.IsFalse(result.IsSuccess);
            StringAssert.StartsWith("No modifications specified", result.Error);
        }

        [Test]
        public void InlineStylesAreAppliedAndUnknownOnesAreSkipped()
        {
            var label = new Label { name = "x" };
            var done = new System.Collections.Generic.List<string>();

            UiInlineStyles.Apply(label, JObject.Parse("{\"opacity\":0.5,\"zIndexish\":1,\"font-size\":12}"), done);

            CollectionAssert.AreEqual(new[] { "opacity=0.5", "[skipped] zIndexish (unsupported inline style)", "fontSize=12" }, done);
            Assert.AreEqual(0.5f, label.style.opacity.value, 0.0001f);
        }
    }
}
