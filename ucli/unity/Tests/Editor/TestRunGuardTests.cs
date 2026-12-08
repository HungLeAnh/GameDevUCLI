using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// `test.run` must never save a developer's scene (Slice 4's runs re-serialised a game scene that way): a dirty scene
    /// outside ucli's scratch folders stops the run with an error naming it; scratch scenes are saved.
    /// </summary>
    public class TestRunGuardTests
    {
        [Test]
        public void ACleanSetOfScenesPasses()
        {
            Assert.IsNull(TestRunGuard.Problem(new[] { new OpenSceneInfo("Assets/Game/Main.unity", false) }));
        }

        [Test]
        public void ADirtyDeveloperSceneStopsTheRunNamingIt()
        {
            var problem = TestRunGuard.Problem(new[] { new OpenSceneInfo("Assets/Game/Main.unity", true) });

            StringAssert.Contains("Assets/Game/Main.unity", problem);
            StringAssert.Contains("unsaved", problem);
        }

        [Test]
        public void ADirtyUntitledSceneStopsTheRunToo()
        {
            var problem = TestRunGuard.Problem(new[] { new OpenSceneInfo("", true) });

            StringAssert.Contains("untitled", problem);
        }

        [TestCase("Assets/__ucli_golden/GoldenScene.unity")]
        [TestCase("Assets/__ucli_live/Live.unity")]
        public void ADirtySceneInAUcliScratchFolderIsToBeSavedNotRefused(string path)
        {
            var scenes = new[] { new OpenSceneInfo(path, true) };

            Assert.IsNull(TestRunGuard.Problem(scenes));
            CollectionAssert.AreEqual(new[] { path }, TestRunGuard.ScenesToSave(scenes));
        }

        [Test]
        public void ADeveloperSceneIsNeverListedForSaving()
        {
            var scenes = new[] { new OpenSceneInfo("Assets/Game/Main.unity", true), new OpenSceneInfo("", true) };

            CollectionAssert.IsEmpty(TestRunGuard.ScenesToSave(scenes));
        }
    }
}
