using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    public class ComponentTypesTests
    {
        [TestCase("BoxCollider", typeof(BoxCollider))]
        [TestCase("UnityEngine.BoxCollider", typeof(BoxCollider))]
        [TestCase("Light", typeof(Light))]
        [TestCase("SampleBehaviour", typeof(SampleBehaviour))]
        [TestCase("Ucli.Tests.SampleBehaviour", typeof(SampleBehaviour))]
        public void ANameResolvesToTheComponentTypeShortOrQualified(string name, System.Type expected)
        {
            Assert.IsTrue(ComponentTypes.TryResolve(name, out var type, out var error), error);
            Assert.AreEqual(expected, type);
        }

        [Test]
        public void ANameThatIsNoComponentIsAnErrorNamingIt()
        {
            Assert.IsFalse(ComponentTypes.TryResolve("NoSuchComponentXyz", out _, out var error));
            StringAssert.Contains("NoSuchComponentXyz", error);
        }

        [Test]
        public void ATypeThatIsNotAComponentIsNotOffered()
        {
            Assert.IsFalse(ComponentTypes.TryResolve("System.String", out _, out _));
            Assert.IsFalse(ComponentTypes.TryResolve("Vector3", out _, out _));
        }
    }
}
