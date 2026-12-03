using NUnit.Framework;
using UnityEngine;

namespace Ucli.Tests
{
    public class UcliDumpTests : SceneTestBase
    {
        [Test]
        public void ListsPublicMembersAndMarksNonPublicFieldsWithADash()
        {
            var text = UcliDump.Dump(Sample, 1, 20);
            StringAssert.Contains("\n  health: 10", text);
            StringAssert.Contains("\n  -secret: 7", text);
        }

        [Test]
        public void PrintsUnityObjectsAsNameAndType()
        {
            Sample.target = Hidden;
            StringAssert.Contains("target: Hidden (GameObject)", UcliDump.Dump(Sample, 1, 20));
        }

        [Test]
        public void PrintsVectorsAsTuples()
        {
            Sample.offset = new Vector3(1f, 2.5f, 0f);
            StringAssert.Contains("offset: (1,2.5,0)", UcliDump.Dump(Sample, 1, 20));
        }

        [Test]
        public void DepthOneDoesNotExpandNestedObjects()
        {
            Sample.data.value = 5;
            var text = UcliDump.Dump(Sample, 1, 20);
            StringAssert.Contains("data: SampleData", text);
            StringAssert.DoesNotContain("value: 5", text);
        }

        [Test]
        public void DepthTwoExpandsNestedObjectsOneLevel()
        {
            Sample.data.value = 5;
            Sample.data.next = new SampleData { value = 6 };
            var text = UcliDump.Dump(Sample, 2, 20);
            StringAssert.Contains("\n    value: 5", text);
            StringAssert.DoesNotContain("value: 6", text);
        }

        [Test]
        public void CutsAReferenceCycleInsteadOfRecursingForever()
        {
            Sample.data.next = Sample.data;
            var text = UcliDump.Dump(Sample, 10, 20);
            StringAssert.Contains("next: SampleData (cycle)", text);
        }

        [Test]
        public void LimitsHowManyCollectionItemsAreShown()
        {
            Sample.names = new System.Collections.Generic.List<string> { "n1", "n2", "n3", "n4", "n5" };
            var text = UcliDump.Dump(Sample, 1, 2);
            StringAssert.Contains("names: [n1, n2, … +3 more]", text);
            StringAssert.DoesNotContain("n3", text);
        }

        [Test]
        public void DumpsTheStaticMembersOfATypeTarget()
        {
            SampleBehaviour.Counter = 9;
            var text = UcliDump.Dump(typeof(SampleBehaviour), 1, 20);
            StringAssert.StartsWith("Ucli.Tests.SampleBehaviour (static)", text);
            StringAssert.Contains("Counter: 9", text);
        }

        [Test]
        public void ReportsAnUnreadableMemberInPlaceOfAborting()
        {
            // SecretPlusOne reads fine; Fail is a method, so point at a throwing property through a type with one.
            var text = UcliDump.Dump(new ThrowingHolder(), 1, 20);
            StringAssert.Contains("Broken: <InvalidOperationException: nope>", text);
            StringAssert.Contains("Fine: 1", text);
        }

        [Test]
        public void FormatsNullAsNull()
        {
            Assert.AreEqual("null", UcliDump.FormatValue(null));
        }

        private sealed class ThrowingHolder
        {
            public int Fine => 1;

            public int Broken => throw new System.InvalidOperationException("nope");
        }
    }
}
