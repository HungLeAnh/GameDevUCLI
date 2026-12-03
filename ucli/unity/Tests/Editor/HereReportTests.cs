using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Ucli.Tests
{
    public class HereReportTests : UiTestBase
    {
        private static string Build(params (string name, string expr)[] extra)
        {
            return HereReport.Build(extra.ToDictionary(e => e.name, e => e.expr));
        }

        private static string Field(string line, string name)
        {
            var prefix = name + "=";
            return line.Split(' ').FirstOrDefault(part => part.StartsWith(prefix))?.Substring(prefix.Length);
        }

        [Test]
        public void TheLineCarriesSceneTimeFpsAndTimeScale()
        {
            var line = HereReport.Build(new Dictionary<string, string>());

            StringAssert.StartsWith("scene=", line);
            StringAssert.IsMatch(@" t=\d+(\.\d)?s ", line);
            StringAssert.IsMatch(@" fps=\d+ ", line);
            Assert.AreEqual("1", Field(line, "ts"));
        }

        [Test]
        public void TopListsAtMostThreeVisibleCanvasesHighestOrderFirst()
        {
            MakeButton(MakeCanvas("MainCanvas", 0), "Btn_Home");
            MakeButton(MakeCanvas("PopupStarPass", 30), "Btn_Claim");
            MakeButton(MakeCanvas("PopupReward", 10), "Btn_Ok");
            MakeText(MakeCanvas("Hud", 5), "Coins", "120");

            Assert.AreEqual("PopupStarPass>PopupReward>Hud", Field(Build(), "top"));
        }

        [Test]
        public void ACanvasWithNothingVisibleIsNotOnTop()
        {
            MakeButton(MakeCanvas("MainCanvas", 0), "Btn_Home");
            MakeButton(MakeCanvas("PopupEmpty", 40), "Btn_Hidden").gameObject.SetActive(false);

            Assert.AreEqual("MainCanvas", Field(Build(), "top"));
        }

        [Test]
        public void NoVisibleCanvasLeavesTopOut()
        {
            Assert.IsNull(Field(Build(), "top"));
        }

        [Test]
        public void ExtraFieldsAreEvaluatedAndAppendedInOrder()
        {
            var line = Build(("hp", "S:SampleBehaviour.health"), ("mode", "S:SampleBehaviour.mode"));

            StringAssert.EndsWith(" hp=10 mode=Idle", line);
        }

        [Test]
        public void AnExtraFieldThatFailsPrintsAQuestionMark()
        {
            var line = Build(("missing", "S:SampleBehaviour.noSuchField"), ("hp", "S:SampleBehaviour.health"));

            StringAssert.EndsWith(" missing=? hp=10", line);
        }

        [Test]
        public void LongExtraValuesAreCutToSixtyCharacters()
        {
            Sample.names = Enumerable.Repeat("abcdefghij", 20).ToList();

            var line = Build(("names", "S:SampleBehaviour.names"));
            var value = line.Substring(line.IndexOf(" names=") + " names=".Length);

            Assert.That(value.Length, Is.AtMost(60));
            StringAssert.StartsWith("[abcdefghij,", value);
        }
    }
}
