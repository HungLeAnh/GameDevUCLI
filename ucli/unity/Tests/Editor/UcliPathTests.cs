using NUnit.Framework;
using UnityEngine;

namespace Ucli.Tests
{
    public class UcliPathTests : SceneTestBase
    {
        // ---- reading ----

        [Test]
        public void ReadsAStaticPropertyByFullTypeName()
        {
            Assert.AreEqual(Application.unityVersion, UcliPath.Resolve("T:UnityEngine.Application.unityVersion"));
        }

        [Test]
        public void ReadsAStaticFieldByShortTypeName()
        {
            SampleBehaviour.Counter = 42;
            Assert.AreEqual(42, UcliPath.Resolve("T:SampleBehaviour.Counter"));
        }

        [Test]
        public void ReturnsTheTypeItselfWhenTheExpressionStopsAtTheType()
        {
            Assert.AreEqual(typeof(SampleBehaviour), UcliPath.Resolve("T:SampleBehaviour"));
        }

        [Test]
        public void ReadsAFieldOfTheFirstLiveInstance()
        {
            Assert.AreEqual(10, UcliPath.Resolve("S:SampleBehaviour.health"));
        }

        [Test]
        public void ReadsAPrivateField()
        {
            Assert.AreEqual(7, UcliPath.Resolve("S:SampleBehaviour.secret"));
        }

        [Test]
        public void ReadsAGetterOnlyProperty()
        {
            Assert.AreEqual(8, UcliPath.Resolve("S:SampleBehaviour.SecretPlusOne"));
        }

        [Test]
        public void FindsAGameObjectByPathFromTheSceneRoots()
        {
            Assert.AreSame(Root, UcliPath.Resolve("G:/UcliTestRoot"));
        }

        [Test]
        public void FindsAnInactiveChildByPath()
        {
            var found = (GameObject)UcliPath.Resolve("G:/UcliTestRoot/Hidden");
            Assert.AreSame(Hidden, found);
            Assert.IsFalse(found.activeSelf);
        }

        [Test]
        public void FindsAGameObjectByBareName()
        {
            Assert.AreSame(Hidden, UcliPath.Resolve("G:Hidden"));
        }

        [Test]
        public void ReadsAMemberThroughAComponentSegment()
        {
            Assert.AreEqual(10, UcliPath.Resolve("G:/UcliTestRoot:SampleBehaviour.health"));
        }

        [Test]
        public void ReadsAMemberOfTheTransformThatTheGameObjectOwns()
        {
            Assert.AreEqual(Root.transform.childCount, UcliPath.Resolve("G:/UcliTestRoot.transform.childCount"));
        }

        [Test]
        public void ReadsAListElementByIndex()
        {
            Assert.AreEqual("b", UcliPath.Resolve("S:SampleBehaviour.names[1]"));
        }

        [Test]
        public void ReadsADictionaryValueByStringKey()
        {
            Assert.AreEqual(3, UcliPath.Resolve("S:SampleBehaviour.scores[\"alice\"]"));
        }

        [Test]
        public void ReportsTheSegmentWhereThePathHitsNull()
        {
            var ex = Assert.Throws<UcliPathException>(() => UcliPath.Resolve("S:SampleBehaviour.other.health"));
            StringAssert.Contains("null at .other", ex.Message);
        }

        [Test]
        public void SuggestsMembersWithTheSamePrefixIgnoringCase()
        {
            var ex = Assert.Throws<UcliPathException>(() => UcliPath.Resolve("S:SampleBehaviour.HEA"));
            StringAssert.Contains("health", ex.Message);
        }

        [Test]
        public void ListsEveryCandidateWhenATypeNameIsAmbiguous()
        {
            var ex = Assert.Throws<UcliPathException>(() => UcliPath.Resolve("T:Twin"));
            StringAssert.Contains("Ucli.Tests.AmbiguityA.Twin", ex.Message);
            StringAssert.Contains("Ucli.Tests.AmbiguityB.Twin", ex.Message);
        }

        [Test]
        public void ResolvesAnAmbiguousTypeNameWhenGivenInFull()
        {
            Assert.AreEqual(typeof(AmbiguityA.Twin), UcliPath.Resolve("T:Ucli.Tests.AmbiguityA.Twin"));
        }

        [Test]
        public void RefusesAssetPathsWhenNoAssetResolverIsInstalled()
        {
            var installed = UcliPath.AssetResolver;
            UcliPath.AssetResolver = null;
            try
            {
                var ex = Assert.Throws<UcliPathException>(() => UcliPath.Resolve("A:Assets/anything.asset"));
                StringAssert.Contains("Editor only", ex.Message);
            }
            finally { UcliPath.AssetResolver = installed; }
        }

        [Test]
        public void LoadsAnAssetThroughTheInstalledResolver()
        {
            var installed = UcliPath.AssetResolver;
            var stand = ScriptableObject.CreateInstance<ScriptableObject>();
            UcliPath.AssetResolver = path => path == "Assets/stand.asset" ? stand : null;
            try { Assert.AreSame(stand, UcliPath.Resolve("A:Assets/stand.asset")); }
            finally
            {
                UcliPath.AssetResolver = installed;
                Object.DestroyImmediate(stand);
            }
        }

        [Test]
        public void RefusesCallsInAGetExpression()
        {
            var ex = Assert.Throws<UcliPathException>(() => UcliPath.Resolve("S:SampleBehaviour.Add(1,2)"));
            StringAssert.Contains("invoke", ex.Message);
        }

        // ---- assigning ----

        [Test]
        public void AssignsAnInteger()
        {
            UcliPath.Assign("S:SampleBehaviour.health", "25");
            Assert.AreEqual(25, Sample.health);
        }

        [Test]
        public void AssignsAnEnumByBareName()
        {
            UcliPath.Assign("S:SampleBehaviour.mode", "running");
            Assert.AreEqual(SampleMode.Running, Sample.mode);
        }

        [Test]
        public void AssignsAnEnumByQuotedName()
        {
            UcliPath.Assign("S:SampleBehaviour.mode", "\"Running\"");
            Assert.AreEqual(SampleMode.Running, Sample.mode);
        }

        [Test]
        public void AssignsAVector3FromATuple()
        {
            UcliPath.Assign("S:SampleBehaviour.offset", "(1,2.5,-3)");
            Assert.AreEqual(new Vector3(1f, 2.5f, -3f), Sample.offset);
        }

        [Test]
        public void AssignsAGameObjectReference()
        {
            UcliPath.Assign("S:SampleBehaviour.target", "G:/UcliTestRoot/Hidden");
            Assert.AreSame(Hidden, Sample.target);
        }

        [Test]
        public void AssignsAComponentReferenceFromAGameObjectExpression()
        {
            UcliPath.Assign("S:SampleBehaviour.targetTransform", "G:/UcliTestRoot/Hidden");
            Assert.AreSame(Hidden.transform, Sample.targetTransform);
        }

        [Test]
        public void AssignsAListElement()
        {
            UcliPath.Assign("S:SampleBehaviour.names[0]", "\"z\"");
            Assert.AreEqual("z", Sample.names[0]);
        }

        [Test]
        public void AssignsADictionaryEntry()
        {
            UcliPath.Assign("S:SampleBehaviour.scores[\"bob\"]", "9");
            Assert.AreEqual(9, Sample.scores["bob"]);
        }

        [Test]
        public void ExplainsWhySettingAMemberOfAStructCopyFails()
        {
            var ex = Assert.Throws<UcliPathException>(() => UcliPath.Assign("S:SampleBehaviour.offset.x", "1"));
            StringAssert.Contains("value type", ex.Message);
        }

        [Test]
        public void RejectsAValueThatDoesNotConvert()
        {
            var ex = Assert.Throws<UcliPathException>(() => UcliPath.Assign("S:SampleBehaviour.health", "\"abc\""));
            StringAssert.Contains("Int32", ex.Message);
        }

        [Test]
        public void RejectsAnUnknownEnumNameListingTheValues()
        {
            var ex = Assert.Throws<UcliPathException>(() => UcliPath.Assign("S:SampleBehaviour.mode", "Flying"));
            StringAssert.Contains("Idle", ex.Message);
        }

        // ---- invoking ----

        [Test]
        public void InvokesAMethodWithArguments()
        {
            Assert.AreEqual(5, UcliPath.Invoke("S:SampleBehaviour.Add(2,3)"));
        }

        [Test]
        public void InvokesAMethodWithAStringArgument()
        {
            Assert.AreEqual("hi", UcliPath.Invoke("S:SampleBehaviour.Echo(\"hi\")"));
        }

        [Test]
        public void InvokesAVoidMethodForItsSideEffect()
        {
            Assert.IsNull(UcliPath.Invoke("S:SampleBehaviour.Ping()"));
            Assert.IsTrue(Sample.pinged);
        }

        [Test]
        public void InvokesAStaticMethodOnAType()
        {
            Assert.AreEqual(4, System.Convert.ToInt32(UcliPath.Invoke("T:Mathf.Abs(-4)")));
        }

        [Test]
        public void InvokesAMethodInTheMiddleOfAPath()
        {
            Assert.AreEqual("Hidden", UcliPath.Invoke("G:/UcliTestRoot.transform.Find(\"Hidden\").name.ToString()"));
        }

        [Test]
        public void ListsTheCandidatesWhenNoOverloadTakesTheArgumentCount()
        {
            var ex = Assert.Throws<UcliPathException>(() => UcliPath.Invoke("S:SampleBehaviour.Add(1)"));
            StringAssert.Contains("Add(Int32 a, Int32 b)", ex.Message);
        }

        [Test]
        public void ReportsTheInnerExceptionOfAMethodThatThrows()
        {
            var ex = Assert.Throws<UcliPathException>(() => UcliPath.Invoke("S:SampleBehaviour.Fail()"));
            StringAssert.Contains("InvalidOperationException: boom", ex.Message);
        }

        [Test]
        public void RefusesInvokeWithoutACall()
        {
            Assert.Throws<UcliPathException>(() => UcliPath.Invoke("S:SampleBehaviour.health"));
        }

        // ---- type prefix ----

        [Test]
        public void SplitTypePrefixTakesTheLongestDottedPrefixThatNamesAType()
        {
            var members = UcliPath.SplitTypePrefix("UnityEngine.Application.unityVersion", out var type);

            Assert.AreEqual(typeof(Application), type);
            CollectionAssert.AreEqual(new[] { "unityVersion" }, members);
        }

        [Test]
        public void SplitTypePrefixOfABareTypeLeavesNoMembers()
        {
            var members = UcliPath.SplitTypePrefix("SampleBehaviour", out var type);

            Assert.AreEqual(typeof(SampleBehaviour), type);
            Assert.IsEmpty(members);
        }

        [Test]
        public void SplitTypePrefixFailsNamingTheFirstPartWhenNoPrefixIsAType()
        {
            var ex = Assert.Throws<UcliPathException>(() => UcliPath.SplitTypePrefix("NoSuchThing.member", out _));

            Assert.AreEqual("type 'NoSuchThing' not found in the loaded assemblies", ex.Message);
        }
    }
}
