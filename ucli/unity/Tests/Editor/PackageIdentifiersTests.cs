using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>What a package argument may be.</summary>
    public class PackageIdentifiersTests
    {
        [TestCase("com.unity.cinemachine", "com.unity.cinemachine")]
        [TestCase("Com.Unity.Cinemachine@2.9.7", "com.unity.cinemachine@2.9.7")]
        public void ARegistryNameIsLowercasedButItsVersionIsKept(string input, string expected)
        {
            Assert.IsTrue(PackageIdentifiers.TryNormalize(input, out var normalised, out var warning, out var error), error);
            Assert.AreEqual(expected, normalised);
            Assert.IsNull(warning);
        }

        [TestCase("https://github.com/x/y.git")]
        [TestCase("git://host/repo")]
        [TestCase("file:../local-pkg")]
        public void AGitUrlOrFilePathIsAcceptedWithAWarning(string input)
        {
            Assert.IsTrue(PackageIdentifiers.TryNormalize(input, out var normalised, out var warning, out _));
            Assert.AreEqual(input, normalised);
            StringAssert.StartsWith("Installing from", warning);
        }

        [TestCase("")]
        [TestCase("  ")]
        [TestCase("notapackage")]
        [TestCase("-bad.name")]
        public void AnythingElseIsRefused(string input)
        {
            Assert.IsFalse(PackageIdentifiers.TryNormalize(input, out _, out _, out var error));
            Assert.IsNotEmpty(error);
        }

        [Test]
        public void NameOfDropsTheVersion()
        {
            Assert.AreEqual("com.a.b", PackageIdentifiers.NameOf("com.a.b@1.2.3"));
            Assert.AreEqual("https://x/y.git", PackageIdentifiers.NameOf("https://x/y.git"));
        }
    }
}
