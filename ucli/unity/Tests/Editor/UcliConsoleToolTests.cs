using System.Collections;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Ucli.Tests
{
    public class UcliConsoleToolTests
    {
        private static JObject Data(UcliToolResult response) => (JObject)response.Data;

        private static JObject Read(int from, string types = null, string grep = null)
        {
            var request = new JObject { ["action"] = "read", ["from"] = from };
            if (types != null) request["types"] = types;
            if (grep != null) request["grep"] = grep;
            return Data(UcliConsoleOps.Run(request));
        }

        private static int CurrentCount() => (int)Data(UcliConsoleOps.Run(new JObject { ["action"] = "count" }))["count"];

        private static string[] Messages(JObject read) => read["entries"].Select(e => (string)e["msg"]).ToArray();

        [UnityTest]
        public IEnumerator ReadFromTheCursorReturnsAnEntryLoggedAfterTheCursorExactlyOnce()
        {
            var cursor = CurrentCount();
            Debug.Log("ucli-marker-after-cursor");
            yield return null;  // the console picks new entries up on the next editor update

            var first = Read(cursor);
            var second = Read((int)first["count"]);

            CollectionAssert.AreEqual(new[] { "ucli-marker-after-cursor" }, Messages(first));
            Assert.IsEmpty(Messages(second));
        }

        [UnityTest]
        public IEnumerator ReadReportsTheWholeConsoleSizeAsTheNextCursor()
        {
            var before = CurrentCount();
            Debug.Log("ucli-marker-size");
            yield return null;  // the console picks new entries up on the next editor update

            var read = Read(before);

            // Other code may log during that update too, so the cursor is checked against the size right now.
            Assert.AreEqual(CurrentCount(), (int)read["count"]);
            CollectionAssert.Contains(Messages(read), "ucli-marker-size");
        }

        [Test]
        public void ReadFromAPositionPastTheEndReturnsNoEntriesAndTheCurrentCount()
        {
            var count = CurrentCount();

            var read = Read(count + 1000);

            Assert.IsEmpty(Messages(read));
            Assert.AreEqual(count, (int)read["count"]);
        }

        [UnityTest]
        public IEnumerator ReadKeepsOnlyTheRequestedTypes()
        {
            var cursor = CurrentCount();
            Debug.Log("ucli-marker-type-log");
            Debug.LogWarning("ucli-marker-type-warning");
            yield return null;  // the console picks new entries up on the next editor update

            CollectionAssert.AreEqual(new[] { "ucli-marker-type-warning" }, Messages(Read(cursor, types: "warning")));
            Assert.AreEqual("warning", (string)Read(cursor, types: "warning")["entries"][0]["type"]);
            CollectionAssert.AreEqual(new[] { "ucli-marker-type-log", "ucli-marker-type-warning" }, Messages(Read(cursor, types: "log,warning")));
        }

        [UnityTest]
        public IEnumerator ReadKeepsOnlyEntriesMatchingTheGrepPattern()
        {
            var cursor = CurrentCount();
            Debug.Log("ucli-grep-alpha");
            Debug.Log("ucli-grep-beta");
            yield return null;  // the console picks new entries up on the next editor update

            CollectionAssert.AreEqual(new[] { "ucli-grep-beta" }, Messages(Read(cursor, grep: "BETA$")));
        }

        [UnityTest]
        public IEnumerator ReadKeepsOnlyTheFirstLineOfAMultiLineMessage()
        {
            var cursor = CurrentCount();
            Debug.Log("ucli-first-line\nsecond line");
            yield return null;  // the console picks new entries up on the next editor update

            CollectionAssert.AreEqual(new[] { "ucli-first-line" }, Messages(Read(cursor)));
        }

        [UnityTest]
        public IEnumerator ReadKeepsTheNewestEntriesWhenLimited()
        {
            var cursor = CurrentCount();
            Debug.Log("ucli-limit-1");
            Debug.Log("ucli-limit-2");
            yield return null;  // the console picks new entries up on the next editor update
            var request = new JObject { ["action"] = "read", ["from"] = cursor, ["limit"] = 1 };

            CollectionAssert.AreEqual(new[] { "ucli-limit-2" }, Messages(Data(UcliConsoleOps.Run(request))));
        }

        [Test]
        public void AnInvalidGrepPatternIsAnError()
        {
            var response = UcliConsoleOps.Run(new JObject { ["action"] = "read", ["grep"] = "(" });

            StringAssert.Contains("invalid grep", response.Error);
        }

        [Test]
        public void AnUnknownActionIsAnError()
        {
            var response = UcliConsoleOps.Run(new JObject { ["action"] = "nope" });

            StringAssert.Contains("unknown action", response.Error);
        }
    }
}
