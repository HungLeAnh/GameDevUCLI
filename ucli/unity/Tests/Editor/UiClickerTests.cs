using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Ucli.Tests
{
    public class UiClickerTests : UiTestBase
    {
        private UiElement Only(string name) => Scan(all: true).Elements.Single(e => e.Name == name);

        [Test]
        public void ClickSendsPointerDownThenUpThenClick()
        {
            var probe = MakeClickable<PointerProbe>(MakeCanvas("Popup"), "Card");

            var clicked = UiClicker.Click(Only("Card"), out var error);

            Assert.IsTrue(clicked, error);
            CollectionAssert.AreEqual(new[] { "down", "up", "click" }, probe.Events);
        }

        [Test]
        public void ClickInvokesAButtonsOnClick()
        {
            var button = MakeButton(MakeCanvas("Popup"), "Btn_Claim", "CLAIM");
            var invoked = 0;
            button.onClick.AddListener(() => invoked++);

            UiClicker.Click(Only("Btn_Claim"), out _);

            Assert.AreEqual(1, invoked);
        }

        [Test]
        public void ClickReachesAPointerDownOnlyHandler()
        {
            var probe = MakeClickable<DownOnlyProbe>(MakeCanvas("Popup"), "Card");

            UiClicker.Click(Only("Card"), out _);

            Assert.AreEqual(1, probe.Downs);
        }

        [Test]
        public void ClickFailsWhenTheElementWasDestroyedSinceTheScan()
        {
            var probe = MakeClickable<PointerProbe>(MakeCanvas("Popup"), "Card");
            var element = Only("Card");
            Object.DestroyImmediate(probe.gameObject);

            Assert.IsFalse(UiClicker.Click(element, out var error));
            StringAssert.Contains("gone", error);
        }

        [Test]
        public void ClickRefusesATextElement()
        {
            MakeText(MakeCanvas("Popup"), "Title", "Season 1");

            Assert.IsFalse(UiClicker.Click(Only("Title"), out var error));
            StringAssert.Contains("not clickable", error);
        }
    }
}
