using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>Optional packages are reached by name, so a missing package is a null / false, never a compile error.</summary>
    public class OptionalPackageTests
    {
        [Test]
        public void FindReturnsALoadedTypeByFullNameAndNullForAMissingOne()
        {
            Assert.AreEqual(typeof(UnityEngine.Light), OptionalPackage.Find("UnityEngine.Light"));
            Assert.IsNull(OptionalPackage.Find("Not.A.Real.Type"));
        }

        [Test]
        public void FindCanBeNarrowedToOneAssembly()
        {
            Assert.IsNull(OptionalPackage.Find("UnityEngine.Light", "No.Such.Assembly"));
        }

        [Test]
        public void IsInstalledAsksThePackageManager()
        {
            Assert.IsTrue(OptionalPackage.IsInstalled("com.unity.nuget.newtonsoft-json"));
            Assert.IsFalse(OptionalPackage.IsInstalled("com.example.not-installed"));
        }
    }
}
