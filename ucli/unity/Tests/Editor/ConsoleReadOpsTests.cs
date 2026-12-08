using System.Collections;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;
using UnityEngine.TestTools;

namespace Ucli.Tests
{
    /// <summary>`console`, `console errors|log|all` (read) and `console clear`: the Editor console as the client prints it.</summary>
    public class ConsoleReadOpsTests
    {
        private string Marker;

        [SetUp]
        public void PickAMarkerNoEarlierTestLogged()
        {
            Marker = "ucli-console-read-" + System.Guid.NewGuid().ToString("N");
        }

        // The console keeps earlier tests' entries, so a marker only this test logs picks out its own.

        private static JObject Params(string filter, params string[] types)
        {
            var parameters = new JObject { ["format"] = "json", ["filterText"] = filter };
            if (types.Length > 0) parameters["types"] = new JArray(types);
            return parameters;
        }

        private static JArray Entries(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (JArray)result.Data;
        }

        [UnityTest]
        public IEnumerator ReadReturnsMatchingEntriesAsTypeMessageFileLineAndStackTrace()
        {
            Debug.Log(Marker + " plain");
            yield return null;  // the console picks new entries up on the next editor update

            var result = ConsoleReadOps.Read(Params(Marker, "log"));

            var entry = (JObject)Entries(result).Single();
            CollectionAssert.AreEqual(new[] { "type", "message", "file", "line", "stackTrace" }, entry.Properties().Select(p => p.Name));
            Assert.AreEqual("Log", (string)entry["type"]);
            Assert.AreEqual(Marker + " plain", (string)entry["message"]);
            Assert.AreEqual("Retrieved 1 log entries.", result.Message);
            Assert.AreEqual(JTokenType.Null, entry["stackTrace"].Type);
        }

        [UnityTest]
        public IEnumerator ReadWithNoMatchIsAnEmptyListWithTheCountInTheMessage()
        {
            yield return null;

            var result = ConsoleReadOps.Read(Params("ucli-console-read-never-logged-anywhere", "all"));

            Assert.AreEqual(0, Entries(result).Count);
            Assert.AreEqual("Retrieved 0 log entries.", result.Message);
        }

        [UnityTest]
        public IEnumerator ReadKeepsOnlyTheRequestedTypesAndTreatsAllAsEveryType()
        {
            Debug.LogWarning(Marker + " warn");
            Debug.Log(Marker + " info");
            yield return null;

            Assert.AreEqual(new[] { "Warning" }, Entries(ConsoleReadOps.Read(Params(Marker, "warning"))).Select(e => (string)e["type"]).ToArray());
            Assert.AreEqual(2, Entries(ConsoleReadOps.Read(Params(Marker, "all"))).Count);
        }

        [UnityTest]
        public IEnumerator ReadWithoutTypesAsksForErrorsAndWarnings()
        {
            Debug.Log(Marker + " info only");
            yield return null;

            Assert.AreEqual(0, Entries(ConsoleReadOps.Read(Params(Marker))).Count);
        }

        [UnityTest]
        public IEnumerator ReadStopsAfterCountMatchingEntriesOldestFirst()
        {
            Debug.Log(Marker + " one");
            Debug.Log(Marker + " two");
            Debug.Log(Marker + " three");
            yield return null;
            var parameters = Params(Marker, "log");
            parameters["count"] = 2;

            var messages = Entries(ConsoleReadOps.Read(parameters)).Select(e => (string)e["message"]).ToArray();

            CollectionAssert.AreEqual(new[] { Marker + " one", Marker + " two" }, messages);
        }

        [UnityTest]
        public IEnumerator ReadMatchesTheFilterWithoutRegardToCase()
        {
            Debug.Log(Marker.ToUpperInvariant() + " shout");
            yield return null;

            Assert.AreEqual(1, Entries(ConsoleReadOps.Read(Params(Marker, "log"))).Count);
        }

        [UnityTest]
        public IEnumerator ReadSplitsTheMessageFromItsStackTrace()
        {
            LogAssert.Expect(LogType.Error, Marker + " boom");
            Debug.LogError(Marker + " boom");
            yield return null;

            var entry = Entries(ConsoleReadOps.Read(Params(Marker, "error"))).Single();

            Assert.AreEqual(Marker + " boom", (string)entry["message"]);
        }

        [UnityTest]
        public IEnumerator PlainFormatReturnsJustTheMessages()
        {
            Debug.Log(Marker + " text");
            yield return null;
            var parameters = Params(Marker, "log");
            parameters["format"] = "plain";

            var entries = Entries(ConsoleReadOps.Read(parameters));

            CollectionAssert.AreEqual(new[] { Marker + " text" }, entries.Select(e => (string)e));
        }

        [UnityTest]
        public IEnumerator ClearEmptiesTheConsole()
        {
            Debug.Log(Marker + " to clear");
            yield return null;
            Assert.AreEqual(1, Entries(ConsoleReadOps.Read(Params(Marker, "log"))).Count);

            var result = ConsoleReadOps.Clear();
            yield return null;

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("Console cleared successfully.", result.Message);
            Assert.AreEqual(0, UcliLogEntries.Count());
        }
    }
}
