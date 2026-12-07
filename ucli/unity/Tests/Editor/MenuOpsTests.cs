using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>`menu list|run`.</summary>
    public class MenuOpsTests
    {
        private static JObject P(string json) => JObject.Parse(json);

        [Test]
        public void ListAnswersDistinctOrdinalSortedMenuPaths()
        {
            var items = ((JArray)MenuOps.List(new JObject()).Data).Select(t => (string)t).ToList();

            Assert.IsNotEmpty(items);
            CollectionAssert.AreEqual(items.OrderBy(i => i, StringComparer.Ordinal).ToList(), items);
            Assert.AreEqual(items.Count, items.Distinct().Count());
        }

        [Test]
        public void ListFiltersByASubstringIgnoringCase()
        {
            var all = ((JArray)MenuOps.List(new JObject()).Data).Select(t => (string)t).ToList();
            var term = all.First(i => i.Contains("/")).Split('/')[0].ToLowerInvariant();

            var found = ((JArray)MenuOps.List(P("{\"search\":\"" + term + "\"}")).Data).Select(t => (string)t).ToList();

            Assert.IsNotEmpty(found);
            Assert.IsTrue(found.All(i => i.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0));
            Assert.Less(found.Count, all.Count + 1);
        }

        [Test]
        public void ListWithNoMatchIsAnEmptyList()
        {
            Assert.AreEqual(0, ((JArray)MenuOps.List(P("{\"search\":\"UcliNoSuchMenuItemAnywhere\",\"refresh\":true}")).Data).Count);
        }

        [Test]
        public void RunExecutesTheItemAndSaysItWasAttempted()
        {
            string ran = null;

            var result = MenuOps.Run(P("{\"menu_path\":\"Edit/Select All\"}"), path => { ran = path; return true; });

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("Edit/Select All", ran);
            Assert.AreEqual("Attempted to execute menu item: 'Edit/Select All'. Check Unity logs for confirmation or errors.", result.Message);
            Assert.IsNull(result.Data);
        }

        [Test]
        public void RunOfAnItemThatDoesNotExecuteIsAnErrorNamingIt()
        {
            var result = MenuOps.Run(P("{\"menu_path\":\"Nope/Nothing\"}"), path => false);

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Nope/Nothing", result.Error);
        }

        [Test]
        public void RunRefusesQuitAndNeverCallsTheEditor()
        {
            var called = false;

            var result = MenuOps.Run(P("{\"menu_path\":\"File/Quit\"}"), path => { called = true; return true; });

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("blocked", result.Error);
            Assert.IsFalse(called);
        }

        [Test]
        public void RunWithoutAPathNamesTheKey()
        {
            var result = MenuOps.Run(new JObject(), path => true);

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("menu_path", result.Error);
        }
    }
}
