using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// `test list` (wire type `test.list`): the Test Runner's tree flattened to its leaves `{name, full_name, path, mode}`
    /// (path = the names from the root down), filtered by a substring of the name or full name, and paged as the
    /// test/list golden shows (`{items, cursor, nextCursor, totalCount, pageSize, hasMore}`).
    /// </summary>
    public class TestListTests
    {
        private static TestNode Node(string name, string fullName, params TestNode[] children) =>
            new TestNode(name, fullName, children);

        private static TestNode Project() =>
            Node("Game", "Game",
                Node("Tests.dll", "Tests.dll",
                    Node("MathTests", "MathTests",
                        Node("Adds", "MathTests.Adds"),
                        Node("Subtracts", "MathTests.Subtracts")),
                    Node("Sample", "Sample",
                        Node("StarTests", "Sample.StarTests",
                            Node("Shines", "Sample.StarTests.Shines")))));

        [Test]
        public void LeavesAreListedInTreeOrderWithTheirPathFromTheRoot()
        {
            var items = TestTree.Leaves(Project(), "EditMode");

            Assert.AreEqual(
                "[{\"name\":\"Adds\",\"full_name\":\"MathTests.Adds\",\"path\":\"Game/Tests.dll/MathTests/Adds\",\"mode\":\"EditMode\"}," +
                "{\"name\":\"Subtracts\",\"full_name\":\"MathTests.Subtracts\",\"path\":\"Game/Tests.dll/MathTests/Subtracts\",\"mode\":\"EditMode\"}," +
                "{\"name\":\"Shines\",\"full_name\":\"Sample.StarTests.Shines\",\"path\":\"Game/Tests.dll/Sample/StarTests/Shines\",\"mode\":\"EditMode\"}]",
                new JArray(items).ToString(Formatting.None));
        }

        [Test]
        public void ALeafListedTwiceIsListedOnce()
        {
            var twice = Node("Game", "Game", Node("A", "X.A"), Node("A", "X.A"));

            Assert.AreEqual(1, TestTree.Leaves(twice, "EditMode").Count);
        }

        [Test]
        public void TheLeafCountCountsTestsNotSuites()
        {
            Assert.AreEqual(3, TestTree.CountLeaves(Project()));
            Assert.AreEqual(1, TestTree.CountLeaves(Node("Empty", "Empty")));
        }

        [Test]
        public void TheFilterMatchesAPartOfTheNameOrFullNameInAnyCase()
        {
            var items = TestTree.Leaves(Project(), "EditMode");

            CollectionAssert.AreEqual(new[] { "Sample.StarTests.Shines" },
                TestTree.Matching(items, "startests").Select(i => (string)i["full_name"]));
            CollectionAssert.AreEqual(new[] { "MathTests.Adds" }, TestTree.Matching(items, "ADDS").Select(i => (string)i["full_name"]));
            Assert.AreEqual(3, TestTree.Matching(items, null).Count);
        }

        private static List<JToken> Numbers(int count) => Enumerable.Range(0, count).Select(i => (JToken)i).ToList();

        [Test]
        public void AFirstPageSaysWhereTheNextOneStarts()
        {
            Assert.AreEqual("{\"items\":[0,1,2,3,4],\"cursor\":0,\"nextCursor\":5,\"totalCount\":12,\"pageSize\":5,\"hasMore\":true}",
                Paging.Page(Numbers(12), 0, 5).ToString(Formatting.None));
        }

        [Test]
        public void TheLastPageHasNoNextCursor()
        {
            Assert.AreEqual("{\"items\":[10,11],\"cursor\":10,\"nextCursor\":null,\"totalCount\":12,\"pageSize\":5,\"hasMore\":false}",
                Paging.Page(Numbers(12), 10, 5).ToString(Formatting.None));
        }

        [Test]
        public void ACursorOutsideTheListIsClampedIntoIt()
        {
            Assert.AreEqual(0, (int)Paging.Page(Numbers(3), -4, 5)["cursor"]);
            Assert.AreEqual(3, (int)Paging.Page(Numbers(3), 99, 5)["cursor"]);
            Assert.AreEqual(0, Paging.Page(Numbers(3), 99, 5)["items"].Count());
        }

        [TestCase(null, 50)]
        [TestCase(0, 50)]
        [TestCase(-3, 50)]
        [TestCase(7, 7)]
        [TestCase(1000, 200)]
        public void ThePageSizeDefaultsTo50AndIsCappedAt200(int? requested, int used)
        {
            Assert.AreEqual(used, Paging.PageSize(requested, Paging.DefaultPageSize, Paging.MaxPageSize));
        }
    }
}
