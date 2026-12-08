using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;

namespace Ucli.Tests
{
    /// <summary>The status shapes of a build and a batch at each end (MCP's keys, in MCP's order).</summary>
    public class BuildJobTests
    {
        private static readonly DateTime Start = new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);

        [Test]
        public void ACrashedBuildStillReportsZeroFiguresAndItsError()
        {
            var job = new BuildJob("build-1", BuildTarget.Android, "Builds/Android/G.apk");
            job.Begin(Start);
            job.Crash("disk full", Start.AddSeconds(2));

            var status = job.ToStatus();

            CollectionAssert.AreEqual(new[] { "job_id", "result", "platform", "output_path", "started_at", "duration_seconds", "completed_at", "total_size_mb", "errors", "warnings", "error" },
                status.Properties().Select(p => p.Name));
            Assert.AreEqual("failed", (string)status["result"]);
            Assert.AreEqual(2.0, (double)status["duration_seconds"], 1e-9);
            Assert.AreEqual(0, (int)status["errors"]);
        }

        [Test]
        public void ABuildDroppedBeforeItBeganHasNoStartAndNoFigures()
        {
            var job = new BuildJob("build-1", BuildTarget.WebGL, "Builds/WebGL/G");
            job.Drop(Start);

            var status = job.ToStatus();

            CollectionAssert.AreEqual(new[] { "job_id", "result", "platform", "output_path", "duration_seconds", "completed_at" },
                status.Properties().Select(p => p.Name));
            Assert.AreEqual("cancelled", (string)status["result"]);
            Assert.IsTrue(job.IsFinished);
        }

        [Test]
        public void ABatchCancelledMidwaySkipsWhatIsLeftAndShowsItsKeys()
        {
            var batch = new BatchJob("batch-1") { State = BuildJobState.Building };
            batch.Children.Add(new BuildJob("build-1", BuildTarget.Android, "a"));
            batch.Children.Add(new BuildJob("build-2", BuildTarget.iOS, "b"));
            var first = batch.Advance();
            first.Begin(Start);
            batch.State = BuildJobState.Cancelled;

            Assert.IsNull(batch.Advance());
            var status = batch.ToStatus();

            CollectionAssert.AreEqual(new[] { "job_id", "result", "completed", "total", "current_build", "builds" }, status.Properties().Select(p => p.Name));
            Assert.AreEqual("build-1", (string)status["current_build"]);
            Assert.AreEqual(1, (int)status["completed"]);
            Assert.AreEqual("skipped", (string)status["builds"][1]["result"]);
        }

        [Test]
        public void ABatchEndsFailedWhenAnyChildFailed()
        {
            var batch = new BatchJob("batch-1") { State = BuildJobState.Building };
            batch.Children.Add(new BuildJob("build-1", BuildTarget.Android, "a"));
            batch.Children.Add(new BuildJob("build-2", BuildTarget.iOS, "b"));
            batch.Advance().Finish(new BuildOutcome { Succeeded = false, Error = "x" }, Start);
            batch.Advance().Finish(new BuildOutcome { Succeeded = true }, Start);

            Assert.IsNull(batch.Advance());
            Assert.AreEqual(BuildJobState.Failed, batch.State);
            Assert.IsNull((string)batch.ToStatus()["current_build"]);
        }
    }
}
