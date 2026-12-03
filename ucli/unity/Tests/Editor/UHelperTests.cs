using NUnit.Framework;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>The global-namespace helpers exec code uses; each is a thin delegate, so these pin the wiring.</summary>
    public class UHelperTests : SceneTestBase
    {
        [Test]
        public void FindReturnsTheLiveInstanceOfAType()
        {
            Assert.AreSame(Sample, U.Find<SampleBehaviour>());
        }

        [Test]
        public void FindAllReturnsEveryLiveInstanceIncludingInactiveOnes()
        {
            var inactive = Hidden.AddComponent<SampleBehaviour>();
            CollectionAssert.AreEquivalent(new[] { Sample, inactive }, U.FindAll<SampleBehaviour>());
        }

        [Test]
        public void GoFindsAGameObjectByPath()
        {
            Assert.AreSame(Hidden, U.Go("/UcliTestRoot/Hidden"));
        }

        [Test]
        public void GoThrowsWhenThereIsNoSuchObject()
        {
            Assert.Throws<UcliPathException>(() => U.Go("/UcliTestRoot/Nope"));
        }

        [Test]
        public void TResolvesATypeByName()
        {
            Assert.AreEqual(typeof(SampleBehaviour), U.T("SampleBehaviour"));
        }

        [Test]
        public void GetReadsAPathRelativeToAnObject()
        {
            Assert.AreEqual(10, U.Get(Sample, "health"));
            Assert.AreEqual("a", U.Get(Sample, "names[0]"));
        }

        [Test]
        public void GetOnATypeReadsStaticMembers()
        {
            Assert.AreEqual(Application.unityVersion, U.Get(U.T("UnityEngine.Application"), "unityVersion"));
        }

        [Test]
        public void SetAssignsAValueRelativeToAnObject()
        {
            U.Set(Sample, "health", 33);
            Assert.AreEqual(33, Sample.health);
        }

        [Test]
        public void SetParsesAStringValueForTheTargetType()
        {
            U.Set(Sample, "offset", "(1,2,3)");
            Assert.AreEqual(new Vector3(1f, 2f, 3f), Sample.offset);
        }

        [Test]
        public void CallInvokesAMethodWithLooseArguments()
        {
            Assert.AreEqual(7, U.Call(Sample, "Add", 3, 4));
        }

        [Test]
        public void CallOnATypeInvokesAStaticMethod()
        {
            Assert.AreEqual(9f, System.Convert.ToSingle(U.Call(U.T("Mathf"), "Max", 3, 9)));
        }

        [Test]
        public void DumpListsTheMembersOfAnObject()
        {
            StringAssert.Contains("health: 10", U.Dump(Sample));
        }
    }
}
