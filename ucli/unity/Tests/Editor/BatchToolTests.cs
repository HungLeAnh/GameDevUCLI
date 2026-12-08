using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge;

namespace Ucli.Tests
{
    /// <summary>`bridge.batch`: order, per-command results, stop_on_error and the command limit, against a table of fake tools.</summary>
    public class BatchToolTests
    {
        private BridgeToolTable _table;
        private List<string> _ran;

        [SetUp]
        public void MakeTable()
        {
            _ran = new List<string>();
            _table = new BridgeToolTable();
            _table.Register("echo", p =>
            {
                _ran.Add("echo " + p["n"]);
                return UcliToolResult.Ok(new JObject { ["n"] = p["n"] }, "echoed");
            }, "n");
            _table.Register("fail", p =>
            {
                _ran.Add("fail");
                return UcliToolResult.Fail("boom", new JObject { ["why"] = "because" });
            });
            _table.Register("throw", p =>
            {
                _ran.Add("throw");
                throw new InvalidOperationException("kaput");
            });
            _table.Register("nothing", p => null);
            _table.Register("job", p => UcliToolResult.Pending("j1", "job.poll", 0.5));
            BatchTool.Register(_table);
        }

        private JObject Run(JObject parameters)
        {
            _table.TryGet(BatchTool.WireType, out var entry);
            var result = entry.Handler(parameters);
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (JObject)result.Data;
        }

        private static JObject Batch(bool? stop, params string[] commands) => new JObject
        {
            ["commands"] = new JArray(commands.Select(JToken.Parse)),
            ["stop_on_error"] = stop,
        };

        [Test]
        public void ItRunsTheCommandsInOrderAndAnswersOneEntryEach()
        {
            var data = Run(Batch(null, "{\"type\":\"echo\",\"params\":{\"n\":1}}", "{\"type\":\"echo\",\"params\":{\"n\":2}}"));

            CollectionAssert.AreEqual(new[] { "echo 1", "echo 2" }, _ran);
            var results = (JArray)data["results"];
            Assert.AreEqual(2, results.Count);
            Assert.IsTrue((bool)results[0]["ok"]);
            Assert.AreEqual(1, (int)results[0]["result"]["data"]["n"]);
            Assert.AreEqual("echoed", (string)results[1]["result"]["message"]);
            Assert.IsTrue((bool)results[1]["result"]["success"]);
        }

        [Test]
        public void AFailureIsItsEntryAndTheRestStillRunWithoutStopOnError()
        {
            var data = Run(Batch(false, "{\"type\":\"echo\",\"params\":{\"n\":1}}", "{\"type\":\"fail\"}", "{\"type\":\"echo\",\"params\":{\"n\":3}}"));

            var results = (JArray)data["results"];
            Assert.AreEqual(3, results.Count);
            Assert.IsFalse((bool)results[1]["ok"]);
            Assert.AreEqual("boom", (string)results[1]["error"]);
            Assert.AreEqual("because", (string)results[1]["data"]["why"]);
            Assert.IsNull(results[1]["result"]);
            Assert.IsTrue((bool)results[2]["ok"]);
            CollectionAssert.AreEqual(new[] { "echo 1", "fail", "echo 3" }, _ran);
        }

        [Test]
        public void StopOnErrorEndsTheBatchAtTheFirstFailureAndReportsOnlyWhatRan()
        {
            var data = Run(Batch(true, "{\"type\":\"echo\",\"params\":{\"n\":1}}", "{\"type\":\"fail\"}", "{\"type\":\"echo\",\"params\":{\"n\":3}}"));

            Assert.AreEqual(2, ((JArray)data["results"]).Count);
            CollectionAssert.AreEqual(new[] { "echo 1", "fail" }, _ran);
        }

        [Test]
        public void MoreThanTheLimitIsRefusedBeforeAnythingRuns()
        {
            var commands = Enumerable.Repeat("{\"type\":\"echo\",\"params\":{\"n\":1}}", BatchTool.MaxCommands + 1).ToArray();
            _table.TryGet(BatchTool.WireType, out var entry);

            var result = entry.Handler(Batch(null, commands));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains($"{BatchTool.MaxCommands + 1}", result.Error);
            CollectionAssert.IsEmpty(_ran);
        }

        [Test]
        public void ExactlyTheLimitRuns()
        {
            var commands = Enumerable.Repeat("{\"type\":\"echo\",\"params\":{\"n\":1}}", BatchTool.MaxCommands).ToArray();

            Assert.AreEqual(BatchTool.MaxCommands, ((JArray)Run(Batch(null, commands))["results"]).Count);
        }

        [Test]
        public void TheLimitIs25AndTheManifestAdvertisesIt()
        {
            _table.TryGet(BatchTool.WireType, out var entry);

            Assert.AreEqual(25, BatchTool.MaxCommands);
            Assert.AreEqual(25, entry.MaxCommands);
            CollectionAssert.AreEquivalent(new[] { "commands", "stop_on_error" }, entry.ParamKeys);
        }

        [Test]
        public void ATypeThatIsUnknownMissingOrTheBatchItselfIsThatEntrysError()
        {
            var data = Run(Batch(null, "{\"type\":\"no.such\"}", "{\"params\":{}}", "{\"type\":\"bridge.batch\",\"params\":{\"commands\":[]}}", "\"text\""));

            var results = ((JArray)data["results"]).Cast<JObject>().ToList();
            Assert.AreEqual("unknown tool no.such", (string)results[0]["error"]);
            StringAssert.Contains("needs a 'type'", (string)results[1]["error"]);
            StringAssert.Contains("cannot be nested", (string)results[2]["error"]);
            StringAssert.Contains("needs a 'type'", (string)results[3]["error"]);
            Assert.IsTrue(results.All(r => !(bool)r["ok"]));
        }

        [Test]
        public void AHandlerThatThrowsOrAnswersNothingIsThatEntrysErrorAndTheBatchGoesOn()
        {
            var data = Run(Batch(null, "{\"type\":\"throw\"}", "{\"type\":\"nothing\"}", "{\"type\":\"echo\",\"params\":{\"n\":9}}"));

            var results = (JArray)data["results"];
            Assert.AreEqual("throw failed: InvalidOperationException: kaput", (string)results[0]["error"]);
            Assert.AreEqual("nothing returned no result", (string)results[1]["error"]);
            Assert.IsTrue((bool)results[2]["ok"]);
        }

        [Test]
        public void ACommandWithoutParamsGetsAnEmptyObject()
        {
            JObject seen = null;
            _table.Register("see", p =>
            {
                seen = p;
                return UcliToolResult.Ok();
            });

            Run(Batch(null, "{\"type\":\"see\"}"));

            Assert.IsNotNull(seen);
            Assert.AreEqual(0, seen.Count);
        }

        [Test]
        public void APendingCommandKeepsItsPendingMarkerInTheEntry()
        {
            var data = Run(Batch(null, "{\"type\":\"job\"}"));

            Assert.IsTrue((bool)data["results"][0]["ok"]);
            Assert.AreEqual("j1", (string)data["results"][0]["result"]["pending"]["job_id"]);
            Assert.AreEqual("job.poll", (string)data["results"][0]["result"]["pending"]["poll"]);
        }

        [Test]
        public void ARequestWithoutAListOfCommandsIsRefused()
        {
            _table.TryGet(BatchTool.WireType, out var entry);

            Assert.IsFalse(entry.Handler(new JObject()).IsSuccess);
            Assert.IsFalse(entry.Handler(null).IsSuccess);
            Assert.IsFalse(entry.Handler(new JObject { ["commands"] = "echo" }).IsSuccess);
        }

        [Test]
        public void AnEmptyBatchAnswersNoResults()
        {
            Assert.AreEqual(0, ((JArray)Run(Batch(null))["results"]).Count);
        }
    }
}
