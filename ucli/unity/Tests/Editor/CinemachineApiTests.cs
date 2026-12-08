using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>Selection logic of <see cref="CinemachineApi"/> against stand-ins shaped like Cinemachine 2 and 3 (the package itself is optional).</summary>
    public class CinemachineApiTests
    {
        private interface ICinemachineCamera { }

        // The Cinemachine 2 shape: the brain answers "is this camera live", the camera has no IsLive property.
        private class Cm2Brain
        {
            public bool IsLive(ICinemachineCamera vcam, bool dominantChildOnly = false) => vcam != null && !dominantChildOnly;

            public bool IsLive(string unrelated, bool flag) => false;
        }

        private class Cm3Brain
        {
            public bool IsLive(ICinemachineCamera vcam) => true;
        }

        private class NoIsLiveBrain { }

        private class ComponentBase { }

        private class Body : ComponentBase { }

        private class NotAStage { }

        [Test]
        public void IsLiveMethodIsTheBrainOverloadTakingTheCameraInterfaceAndBool()
        {
            var method = CinemachineApi.SelectIsLiveMethod(typeof(Cm2Brain));
            Assert.IsNotNull(method);
            Assert.AreEqual(typeof(ICinemachineCamera), method.GetParameters()[0].ParameterType);
            Assert.AreEqual(typeof(bool), method.GetParameters()[1].ParameterType);
        }

        [Test]
        public void IsLiveMethodIsNullWhenTheBrainHasNoSuchOverload()
        {
            Assert.IsNull(CinemachineApi.SelectIsLiveMethod(typeof(Cm3Brain)));
            Assert.IsNull(CinemachineApi.SelectIsLiveMethod(typeof(NoIsLiveBrain)));
            Assert.IsNull(CinemachineApi.SelectIsLiveMethod(null));
        }

        [Test]
        public void IsLiveInvokesTheSelectedMethodWithFalseForDominantChildOnly()
        {
            var method = CinemachineApi.SelectIsLiveMethod(typeof(Cm2Brain));
            Assert.IsTrue(CinemachineApi.InvokeIsLive(method, new Cm2Brain(), new FakeCamera()));
        }

        private class FakeCamera : ICinemachineCamera { }

        [Test]
        public void OnlySubclassesOfThePipelineBaseCountAsPipelineComponents()
        {
            Assert.IsTrue(CinemachineApi.IsPipelineComponentType(typeof(Body), typeof(ComponentBase)));
            Assert.IsFalse(CinemachineApi.IsPipelineComponentType(typeof(NotAStage), typeof(ComponentBase)));
            Assert.IsFalse(CinemachineApi.IsPipelineComponentType(typeof(ComponentBase), typeof(ComponentBase)));
            Assert.IsFalse(CinemachineApi.IsPipelineComponentType(null, typeof(ComponentBase)));
            Assert.IsFalse(CinemachineApi.IsPipelineComponentType(typeof(Body), null));
        }

        [Test]
        public void VersionIsNullWithoutCinemachineAndNeverTheAssemblyVersion()
        {
            Assume.That(CinemachineApi.Installed, Is.False);
            Assert.IsNull(CinemachineApi.Version);
        }
    }
}
