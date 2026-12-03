using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace Ucli.Tests
{
    /// <summary>The scanner is a pure function of the scene: canvases are built per test and scanned directly.</summary>
    public class UiScannerTests : UiTestBase
    {
        private static string[] Names(UiScan scan) => scan.Elements.Select(e => e.Name).ToArray();

        // ---- what is listed ---------------------------------------------------------------------

        [Test]
        public void AVisibleButtonIsListedWithItsLabel()
        {
            var canvas = MakeCanvas("Popup");
            MakeButton(canvas, "Btn_Claim", "CLAIM");

            var element = Scan().Elements.Single();

            Assert.AreEqual('b', element.Kind);
            Assert.AreEqual("Btn_Claim", element.Name);
            Assert.AreEqual("CLAIM", element.Label);
            Assert.IsTrue(element.Interactable);
        }

        [Test]
        public void AStandaloneLegacyTextIsListedAsText()
        {
            MakeText(MakeCanvas("Popup"), "Title", "Season 1");

            var element = Scan().Elements.Single();

            Assert.AreEqual('t', element.Kind);
            Assert.AreEqual("Season 1", element.Label);
        }

        [Test]
        public void ATmpTextInsideAButtonBecomesItsLabelAndIsNotListedAgain()
        {
            var button = MakeButton(MakeCanvas("Popup"), "Btn_Play");
            MakeTmpText(button, "Caption", "PLAY");

            var element = Scan().Elements.Single();

            Assert.AreEqual("PLAY", element.Label);
        }

        [Test]
        public void RichTextTagsAreStrippedFromLabels()
        {
            MakeButton(MakeCanvas("Popup"), "Btn_Go", "<color=#ff0000>GO</color> <b>now</b>");

            Assert.AreEqual("GO now", Scan().Elements.Single().Label);
        }

        [Test]
        public void ACustomPointerDownHandlerCountsAsClickable()
        {
            MakeClickable<DownOnlyProbe>(MakeCanvas("Popup"), "Card");

            var element = Scan().Elements.Single();

            Assert.AreEqual('b', element.Kind);
            Assert.AreEqual("Card", element.Name);
        }

        // ---- what is hidden ---------------------------------------------------------------------

        [Test]
        public void InactiveObjectsAreOmitted()
        {
            var canvas = MakeCanvas("Popup");
            MakeButton(canvas, "Btn_Visible");
            MakeButton(canvas, "Btn_Inactive").gameObject.SetActive(false);

            CollectionAssert.AreEqual(new[] { "Btn_Visible" }, Names(Scan()));
        }

        [Test]
        public void ACanvasGroupWithAlphaZeroHidesItsWholeSubtree()
        {
            var canvas = MakeCanvas("Popup");
            var faded = MakeRect(canvas, "Faded");
            faded.gameObject.AddComponent<CanvasGroup>().alpha = 0f;
            MakeButton(faded, "Btn_Faded", "HIDDEN");
            MakeButton(canvas, "Btn_Shown");

            CollectionAssert.AreEqual(new[] { "Btn_Shown" }, Names(Scan()));
        }

        [Test]
        public void AZeroSizeElementIsOmittedButItsChildrenAreStillListed()
        {
            var canvas = MakeCanvas("Popup");
            var container = MakeRect(canvas, "Container", 0);
            container.gameObject.AddComponent<Button>();
            MakeButton(container, "Btn_Child");

            CollectionAssert.AreEqual(new[] { "Btn_Child" }, Names(Scan()));
        }

        [Test]
        public void ADisabledCanvasListsNothing()
        {
            var canvas = MakeCanvas("Popup");
            MakeButton(canvas, "Btn_Claim");
            canvas.enabled = false;

            Assert.IsEmpty(Scan().Elements);
        }

        [Test]
        public void ANonInteractableButtonIsMarkedOff()
        {
            MakeButton(MakeCanvas("Popup"), "Btn_Close").interactable = false;

            var scan = Scan();

            Assert.IsFalse(scan.Elements.Single().Interactable);
            StringAssert.Contains("Btn_Close", scan.Render());
            StringAssert.EndsWith(" off", scan.Render().Split('\n').Last());
        }

        // ---- grouping and order -----------------------------------------------------------------

        [Test]
        public void CanvasesAreListedHighestSortingOrderFirst()
        {
            MakeButton(MakeCanvas("MainCanvas", 0), "Btn_Home");
            MakeButton(MakeCanvas("PopupStarPass", 30), "Btn_Claim");
            MakeButton(MakeCanvas("PopupReward", 10), "Btn_Ok");

            var scan = Scan();

            CollectionAssert.AreEqual(new[] { "Btn_Claim", "Btn_Ok", "Btn_Home" }, Names(scan));
            Assert.AreEqual("PopupStarPass", scan.Elements[0].CanvasRoot);
            Assert.AreEqual(30, scan.Elements[0].Order);
            StringAssert.StartsWith("== PopupStarPass (order 30)\n", scan.Render());
        }

        [Test]
        public void ANestedCanvasWithOverrideSortingIsItsOwnGroup()
        {
            var main = MakeCanvas("MainCanvas", 0);
            MakeButton(main, "Btn_Home");
            var overlay = MakeRect(main, "Overlay").gameObject.AddComponent<Canvas>();
            overlay.overrideSorting = true;
            overlay.sortingOrder = 50;
            MakeButton(overlay, "Btn_Overlay");

            var scan = Scan();

            CollectionAssert.AreEqual(new[] { "Btn_Overlay", "Btn_Home" }, Names(scan));
            Assert.AreEqual("Overlay", scan.Elements[0].CanvasRoot);
            Assert.AreEqual("MainCanvas", scan.Elements[1].CanvasRoot);
        }

        [Test]
        public void IdsAreSequentialFromOneInListingOrder()
        {
            var canvas = MakeCanvas("Popup");
            MakeButton(canvas, "Btn_A");
            MakeText(canvas, "Title", "Hello");

            var scan = Scan();

            CollectionAssert.AreEqual(new[] { 1, 2 }, scan.Elements.Select(e => e.Id).ToArray());
            Assert.AreEqual("Title", scan.ById(2).Name);
            Assert.IsNull(scan.ById(3));
        }

        // ---- rendering --------------------------------------------------------------------------

        [Test]
        public void RenderPrintsOneLinePerElementUnderItsCanvasHeader()
        {
            var canvas = MakeCanvas("PopupStarPass", 30);
            MakeButton(canvas, "Btn_Claim", "CLAIM");
            MakeText(canvas, "Title", "Season 1");

            var lines = Scan().Render().Split('\n');

            Assert.AreEqual("== PopupStarPass (order 30)", lines[0]);
            StringAssert.StartsWith("#1 [b] Btn_Claim \"CLAIM\" (", lines[1]);
            Assert.AreEqual("#2 [t] \"Season 1\"", lines[2]);
        }

        [Test]
        public void TextOnlyRendersOnlyTexts()
        {
            var canvas = MakeCanvas("Popup");
            MakeButton(canvas, "Btn_Claim", "CLAIM");
            MakeText(canvas, "Title", "Season 1");

            var text = Scan(textOnly: true).Render();

            StringAssert.DoesNotContain("Btn_Claim", text);
            StringAssert.Contains("\"Season 1\"", text);
        }

        [Test]
        public void AnEmptyScreenRendersAPlaceholder()
        {
            Assert.AreEqual("(no visible UI)", Scan().Render());
        }

        [Test]
        public void UnderLimitsTheScanToOneSubtree()
        {
            var canvas = MakeCanvas("Popup");
            var panel = MakeRect(canvas, "Panel");
            MakeButton(panel, "Btn_Inside");
            MakeButton(canvas, "Btn_Outside");

            CollectionAssert.AreEqual(new[] { "Btn_Inside" }, Names(Scan(under: "/Popup/Panel")));
        }

        // ---- matching ---------------------------------------------------------------------------

        [Test]
        public void MatchByHashIdReturnsThatElement()
        {
            var canvas = MakeCanvas("Popup");
            MakeButton(canvas, "Btn_A");
            MakeButton(canvas, "Btn_B");

            Assert.AreEqual("Btn_B", Scan().Match("#2").Single().Name);
        }

        [Test]
        public void AnExactLabelWinsOverAnExactName()
        {
            var canvas = MakeCanvas("Popup");
            MakeButton(canvas, "Play", "START");
            MakeButton(canvas, "Btn_Start", "Play");

            Assert.AreEqual("Btn_Start", Scan().Match("Play").Single().Name);
        }

        [Test]
        public void AnExactNameWinsOverAPartialLabel()
        {
            var canvas = MakeCanvas("Popup");
            MakeButton(canvas, "Btn_Shop", "Open Btn_Close later");
            MakeButton(canvas, "Btn_Close");

            Assert.AreEqual("Btn_Close", Scan().Match("Btn_Close").Single().Name);
        }

        [Test]
        public void APathSuffixMatchesOnWholeSegments()
        {
            var canvas = MakeCanvas("Popup");
            MakeButton(MakeRect(canvas, "Footer"), "Btn_Ok");
            MakeButton(MakeRect(canvas, "Header"), "Btn_Ok");

            Assert.AreEqual("/Popup/Footer/Btn_Ok", Scan().Match("Footer/Btn_Ok").Single().Path);
        }

        [Test]
        public void ACaseInsensitiveFragmentMatchesLabelOrName()
        {
            var canvas = MakeCanvas("Popup");
            MakeButton(canvas, "Btn_Claim", "CLAIM ALL");

            Assert.AreEqual("Btn_Claim", Scan().Match("claim a").Single().Name);
        }

        [Test]
        public void SeveralMatchesAtTheFirstMatchingLevelAreAllReturned()
        {
            var canvas = MakeCanvas("Popup");
            MakeButton(canvas, "Btn_Left", "OK");
            MakeButton(canvas, "Btn_Right", "OK");
            MakeButton(canvas, "Btn_Other", "OK then");

            CollectionAssert.AreEqual(new[] { "Btn_Left", "Btn_Right" }, Scan().Match("OK").Select(e => e.Name).ToArray());
        }

        [Test]
        public void AFilterIsAppliedBeforeThePrecedenceLevels()
        {
            var canvas = MakeCanvas("Popup");
            MakeText(canvas, "Title", "Shop");
            MakeButton(canvas, "Btn_Shop", "Open shop");

            var clickable = Scan().Match("Shop", e => e.Kind == 'b');

            Assert.AreEqual("Btn_Shop", clickable.Single().Name);
        }

        [Test]
        public void NoMatchReturnsAnEmptyList()
        {
            MakeButton(MakeCanvas("Popup"), "Btn_A");

            Assert.IsEmpty(Scan().Match("nothing like it"));
        }
    }
}
