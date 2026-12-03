using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// Occlusion: what a tap at each element's centre would reach. EditMode cannot raycast for real (an EventSystem
    /// and its raycasters register only in OnEnable, which edit mode never calls for them, and GraphicRaycaster
    /// skips graphics until a rendered frame gives them a depth), so these tests inject the raycast through
    /// <see cref="UiScanOptions.TopHitAt"/> and exercise everything the scanner decides from its answer.
    /// </summary>
    public class UiOcclusionTests : UiTestBase
    {
        private static UiElement Named(UiScan scan, string name) => scan.Elements.Single(e => e.Name == name);

        [Test]
        public void ATransparentOverlayAboveAButtonBlocksIt()
        {
            var canvas = MakeCanvas("Popup");
            var button = MakeButton(canvas, "Btn_Buy", "BUY");
            var overlay = MakeImage(canvas, "Overlay", 400);
            overlay.color = Color.clear;

            var scan = ScanWithRaycast(TopmostOf(overlay, button.image), all: true);

            Assert.AreEqual("Overlay", Named(scan, "Btn_Buy").BlockedBy);
        }

        [Test]
        public void ATapLandingOnAChildOfTheButtonReachesIt()
        {
            var button = MakeButton(MakeCanvas("Popup"), "Btn_Play");
            var icon = MakeImage(button, "Icon", 50);

            var scan = ScanWithRaycast(TopmostOf(icon, button.image));

            Assert.IsNull(Named(scan, "Btn_Play").BlockedBy);
        }

        [Test]
        public void AClickableNoRaycastReachesIsBlocked()
        {
            MakeButton(MakeCanvas("Popup"), "Btn_Ghost");

            var scan = ScanWithRaycast(TopmostOf(), all: true);

            Assert.AreEqual("(no raycast hit)", Named(scan, "Btn_Ghost").BlockedBy);
        }

        [Test]
        public void AHigherCanvasCoveringATextHidesIt()
        {
            MakeText(MakeCanvas("Main", 0), "Title", "Season 1");
            var shade = MakeImage(MakeCanvas("Dialog", 10), "Shade", 400);

            var scan = ScanWithRaycast(TopmostOf(shade), all: true);

            Assert.AreEqual("Shade", Named(scan, "Title").BlockedBy);
        }

        [Test]
        public void AGraphicOfTheTextsOwnCanvasDoesNotHideIt()
        {
            var canvas = MakeCanvas("Main");
            var panel = MakeImage(canvas, "Panel", 400);
            MakeText(canvas, "Title", "Season 1");

            var scan = ScanWithRaycast(TopmostOf(panel));

            Assert.IsNull(Named(scan, "Title").BlockedBy);
        }

        [Test]
        public void AnElementOffScreenIsFlaggedOffscreen()
        {
            var button = MakeButton(MakeCanvas("Popup"), "Btn_Far");
            ((RectTransform)button.transform).anchoredPosition = new Vector2(100000, 100000);

            var scan = ScanWithRaycast(TopmostOf(button.image), all: true);

            Assert.AreEqual("(offscreen)", Named(scan, "Btn_Far").BlockedBy);
        }

        [Test]
        public void RenderHidesBlockedElementsUnlessAllIsAsked()
        {
            var canvas = MakeCanvas("Popup");
            var buy = MakeButton(canvas, "Btn_Buy", "BUY");
            var free = MakeButton(canvas, "Btn_Free", "FREE");
            var overlay = MakeImage(canvas, "Overlay", 20);
            ((RectTransform)buy.transform).anchoredPosition = new Vector2(-60, 0);
            ((RectTransform)free.transform).anchoredPosition = new Vector2(60, 0);
            ((RectTransform)overlay.transform).anchoredPosition = new Vector2(-60, 0);
            var raycast = TopmostOf(overlay, buy.image, free.image);

            var shown = ScanWithRaycast(raycast).Render();
            var everything = ScanWithRaycast(raycast, all: true).Render();

            StringAssert.DoesNotContain("Btn_Buy", shown);
            StringAssert.Contains("Btn_Free", shown);
            StringAssert.Contains("blocked by Overlay", everything);
        }

        [Test]
        public void WithoutAnEventSystemOcclusionIsNotChecked()
        {
            MakeButton(MakeCanvas("Popup"), "Btn_Buy");

            Assert.IsNull(Scan(all: true).Elements.Single().BlockedBy);
        }
    }
}
