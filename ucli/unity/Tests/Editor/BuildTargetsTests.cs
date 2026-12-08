using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;

namespace Ucli.Tests
{
    /// <summary>The target names `build` accepts.</summary>
    public class BuildTargetsTests
    {
        [TestCase("android", BuildTarget.Android)]
        [TestCase("ANDROID", BuildTarget.Android)]
        [TestCase("windows64", BuildTarget.StandaloneWindows64)]
        [TestCase("macos", BuildTarget.StandaloneOSX)]
        [TestCase("linux", BuildTarget.StandaloneLinux64)]
        [TestCase("webgl", BuildTarget.WebGL)]
        [TestCase("ios", BuildTarget.iOS)]
        public void AKnownNameResolves(string name, BuildTarget expected)
        {
            Assert.IsTrue(BuildTargets.TryResolve(name, out var target));
            Assert.AreEqual(expected, target);
        }

        [Test]
        public void NoNameMeansTheActiveTarget()
        {
            Assert.IsTrue(BuildTargets.TryResolve(null, out var target));
            Assert.AreEqual(EditorUserBuildSettings.activeBuildTarget, target);
        }

        [Test]
        public void AnUnknownNameOrANumberIsRefusedWithTheValidList()
        {
            Assert.IsFalse(BuildTargets.TryResolve("amiga", out _));
            Assert.IsFalse(BuildTargets.TryResolve("13", out _));
            StringAssert.StartsWith("Unknown build target: 'amiga'. Valid targets: windows64, osx, linux64, android, ios, webgl, uwp, tvos", BuildTargets.UnknownMessage("amiga"));
        }

        [Test]
        public void GroupsFollowTheTarget()
        {
            Assert.AreEqual(BuildTargetGroup.Android, BuildTargets.GroupOf(BuildTarget.Android));
            Assert.AreEqual(BuildTargetGroup.Standalone, BuildTargets.GroupOf(BuildTarget.StandaloneWindows64));
        }

        [Test]
        public void DefaultOutputPathsFollowThePlatformConvention()
        {
            Assert.AreEqual("Builds/StandaloneWindows64/Game.exe", BuildTargets.DefaultOutputPath(BuildTarget.StandaloneWindows64, "Game", false));
            Assert.AreEqual("Builds/Android/Game.aab", BuildTargets.DefaultOutputPath(BuildTarget.Android, "Game", true));
            Assert.AreEqual("Builds/Android/Game.apk", BuildTargets.DefaultOutputPath(BuildTarget.Android, "Game", false));
            Assert.AreEqual("Builds/WebGL/Game", BuildTargets.DefaultOutputPath(BuildTarget.WebGL, "Game", false));
        }

        [Test]
        public void OptionNamesSetTheirFlags()
        {
            var options = BuildOptionNames.Parse(new[] { "clean_build", "AUTO_RUN", "unknown" }, true);

            Assert.AreEqual(BuildOptions.Development | BuildOptions.CleanBuildCache | BuildOptions.AutoRunPlayer, options);
            Assert.AreEqual(BuildOptions.None, BuildOptionNames.Parse(null, false));
        }
    }
}
