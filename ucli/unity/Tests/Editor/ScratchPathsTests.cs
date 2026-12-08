using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>The only folders ucli's tooling may write scenes and assets into without being asked to by name.</summary>
    public class ScratchPathsTests
    {
        [TestCase("Assets/__ucli_golden/GoldenScene.unity", true)]
        [TestCase("Assets/__ucli_golden", true)]
        [TestCase("Assets/__ucli_live/x/y.unity", true)]
        [TestCase("assets/__ucli_live/x.unity", true)]
        [TestCase("Assets/__ucli_goldenish/x.unity", false)]
        [TestCase("Assets/OwnGame/Scenes/Startup.unity", false)]
        [TestCase("Assets/__ucli_live/../OwnGame/Startup.unity", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void OnlyThePathsInsideAScratchFolderAreScratch(string path, bool expected)
        {
            Assert.AreEqual(expected, ScratchPaths.IsScratch(path));
        }
    }
}
