using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Ucli.Tests
{
    /// <summary>`build run|status|batch|cancel|settings|scenes|platform` over a fake pipeline: no player build is ever started.</summary>
    public class BuildOpsTests
    {
        private FakeBuildExecutor executor;
        private readonly List<Action> queue = new List<Action>();
        private int ticks;

        [SetUp]
        public void UseTheFake()
        {
            executor = new FakeBuildExecutor();
            queue.Clear();
            ticks = 0;
            BuildRunner.Use(executor, action => queue.Add(action), () => new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(ticks++));
        }

        [TearDown]
        public void PutTheRealPipelineBack() => BuildRunner.UseUnity();

        private static JObject P(string json) => JObject.Parse(json);

        private void RunQueued()
        {
            while (queue.Count > 0)
            {
                var next = queue[0];
                queue.RemoveAt(0);
                next();
            }
        }

        [Test]
        public void RunSchedulesTheBuildAndAnswersPendingOnBuildStatus()
        {
            var result = BuildOps.Run(P("{\"target\":\"android\",\"output_path\":\"Builds/x.apk\",\"development\":true}"));

            Assert.IsTrue(result.IsPending);
            Assert.AreEqual("build.status", result.PendingJob.PollType);
            Assert.AreEqual("Android", (string)result.Data["platform"]);
            Assert.IsEmpty(executor.Builds);
            Assert.AreEqual(1, queue.Count);
        }

        [Test]
        public void ARunningBuildReportsPendingAndAFinishedOneItsSummary()
        {
            var id = BuildOps.Run(P("{\"target\":\"android\",\"output_path\":\"Builds/x.apk\"}")).PendingJob.JobId;
            var before = BuildOps.Status(P($"{{\"job_id\":\"{id}\"}}"));

            RunQueued();
            var after = BuildOps.Status(P($"{{\"job_id\":\"{id}\"}}"));

            Assert.IsTrue(before.IsPending);
            Assert.AreEqual("pending", (string)before.Data["result"]);
            Assert.IsFalse(after.IsPending);
            Assert.AreEqual("succeeded", (string)after.Data["result"]);
            Assert.AreEqual(1.5, (double)after.Data["total_size_mb"], 0.0001);
            Assert.AreEqual(2, (int)after.Data["warnings"]);
            Assert.AreEqual("Builds/x.apk", executor.Builds[0].OutputPath);
            Assert.AreEqual(BuildOptions.None, executor.Builds[0].Options);
        }

        [Test]
        public void AFailedBuildKeepsItsErrorMessage()
        {
            LogAssert.Expect(LogType.Error, new Regex(@"\[ucli build\] Build failed"));
            executor.Outcome = _ => new BuildOutcome { Succeeded = false, Errors = 3, Error = "compile errors" };
            var id = BuildOps.Run(P("{\"target\":\"android\"}")).PendingJob.JobId;

            RunQueued();
            var result = BuildOps.Status(P($"{{\"job_id\":\"{id}\"}}"));

            Assert.AreEqual("failed", (string)result.Data["result"]);
            Assert.AreEqual("compile errors", (string)result.Data["error"]);
            Assert.AreEqual(3, (int)result.Data["errors"]);
        }

        [Test]
        public void AnExceptionInThePipelineFailsTheJob()
        {
            LogAssert.Expect(LogType.Error, new Regex(@"\[ucli build\] Build failed"));
            executor.Outcome = _ => throw new InvalidOperationException("disk full");
            var id = BuildOps.Run(P("{\"target\":\"android\"}")).PendingJob.JobId;

            RunQueued();

            Assert.AreEqual("disk full", (string)BuildOps.Status(P($"{{\"job_id\":\"{id}\"}}")).Data["error"]);
        }

        [Test]
        public void RunRefusesWhileABuildRunsAnUnknownTargetAndAnUninstalledPlatform()
        {
            executor.IsBuilding = true;
            Assert.AreEqual("A build is already in progress.", BuildOps.Run(P("{}")).Error);
            executor.IsBuilding = false;
            StringAssert.StartsWith("Unknown build target", BuildOps.Run(P("{\"target\":\"amiga\"}")).Error);
            executor.Supported = false;
            StringAssert.Contains("is not installed", BuildOps.Run(P("{\"target\":\"android\"}")).Error);
        }

        [Test]
        public void AScriptingBackendOtherThanMonoOrIl2cppIsRefused()
        {
            var result = BuildOps.Run(P("{\"target\":\"android\",\"scripting_backend\":\"wasm\"}"));

            Assert.AreEqual("Unknown scripting_backend 'wasm'. Valid: mono, il2cpp", result.Error);
        }

        [Test]
        public void StatusOfAnUnknownJobIsAnError()
        {
            Assert.AreEqual("No job found with ID: nope", BuildOps.Status(P("{\"job_id\":\"nope\"}")).Error);
        }

        [Test]
        public void StatusWithNoIdReportsTheLastFinishedBuild()
        {
            BuildOps.Run(P("{\"target\":\"android\"}"));
            RunQueued();

            var result = BuildOps.Status(P("{}"));

            Assert.IsTrue(result.IsSuccess);
            Assert.AreEqual("Last completed build.", result.Message);
        }

        [Test]
        public void ABatchRunsItsTargetsInOrderAndReportsEachOne()
        {
            var start = BuildOps.Batch(P("{\"targets\":[\"android\",\"webgl\"],\"output_dir\":\"Out\"}"));
            var id = start.PendingJob.JobId;
            var running = BuildOps.Status(P($"{{\"job_id\":\"{id}\"}}"));

            RunQueued();
            var done = BuildOps.Status(P($"{{\"job_id\":\"{id}\"}}"));

            Assert.AreEqual(2, (int)start.Data["total"]);
            Assert.IsTrue(running.IsPending);
            Assert.IsFalse(done.IsPending);
            Assert.AreEqual("succeeded", (string)done.Data["result"]);
            Assert.AreEqual(2, (int)done.Data["completed"]);
            Assert.AreEqual(2, executor.Builds.Count);
            Assert.IsTrue(executor.Builds[0].SwitchPlatform);
            StringAssert.StartsWith("Out/Android/", executor.Builds[0].OutputPath);
            Assert.AreEqual(2, ((JArray)done.Data["builds"]).Count);
        }

        [Test]
        public void ABatchWithAFailedChildEndsFailedButStillRunsTheRest()
        {
            LogAssert.Expect(LogType.Error, new Regex(@"\[ucli build\] Build failed"));
            executor.Outcome = invocation => new BuildOutcome { Succeeded = invocation.Target != BuildTarget.Android, Error = "x" };
            var id = BuildOps.Batch(P("{\"targets\":[\"android\",\"webgl\"]}")).PendingJob.JobId;

            RunQueued();

            Assert.AreEqual("failed", (string)BuildOps.Status(P($"{{\"job_id\":\"{id}\"}}")).Data["result"]);
            Assert.AreEqual(2, executor.Builds.Count);
        }

        [Test]
        public void CancellingABatchSkipsTheBuildsThatHaveNotStarted()
        {
            var id = BuildOps.Batch(P("{\"targets\":[\"android\",\"webgl\"]}")).PendingJob.JobId;

            var cancel = BuildOps.Cancel(P($"{{\"job_id\":\"{id}\"}}"));
            RunQueued();
            var status = BuildOps.Status(P($"{{\"job_id\":\"{id}\"}}"));

            Assert.IsTrue(cancel.IsSuccess, cancel.Error);
            Assert.AreEqual("cancelled", (string)status.Data["result"]);
            Assert.AreEqual(1, executor.Builds.Count);
            Assert.AreEqual("skipped", (string)status.Data["builds"][1]["result"]);
        }

        [Test]
        public void CancellingABuildThatHasNotStartedDropsIt()
        {
            var id = BuildOps.Run(P("{\"target\":\"android\"}")).PendingJob.JobId;

            var cancel = BuildOps.Cancel(P($"{{\"job_id\":\"{id}\"}}"));
            RunQueued();

            Assert.IsTrue(cancel.IsSuccess, cancel.Error);
            Assert.IsEmpty(executor.Builds);
            Assert.AreEqual("cancelled", (string)BuildOps.Status(P($"{{\"job_id\":\"{id}\"}}")).Data["result"]);
        }

        [Test]
        public void CancelRefusesAnUnknownJobAndAFinishedOne()
        {
            var id = BuildOps.Run(P("{\"target\":\"android\"}")).PendingJob.JobId;
            RunQueued();

            Assert.AreEqual("No job found with ID: nope", BuildOps.Cancel(P("{\"job_id\":\"nope\"}")).Error);
            Assert.AreEqual("Build is already Succeeded.", BuildOps.Cancel(P($"{{\"job_id\":\"{id}\"}}")).Error);
            Assert.AreEqual("Required parameter 'job_id' is missing or empty.", BuildOps.Cancel(P("{}")).Error);
        }

        [Test]
        public void ABatchNeedsTargetsOrProfilesButNotBoth()
        {
            Assert.AreEqual("'targets' or 'profiles' is required for batch builds.", BuildOps.Batch(P("{}")).Error);
            Assert.AreEqual("Provide 'targets' or 'profiles', not both.", BuildOps.Batch(P("{\"targets\":[\"android\"],\"profiles\":[\"a\"]}")).Error);
        }

        [Test]
        public void SettingsReadAProductNameAndRefuseAnUnknownProperty()
        {
            var read = BuildOps.Settings(P("{\"property\":\"product_name\"}"));
            var unknown = BuildOps.Settings(P("{\"property\":\"nope\"}"));

            Assert.AreEqual(PlayerSettings.productName, (string)read.Data["value"]);
            StringAssert.StartsWith("Unknown property 'nope'. Valid: product_name", unknown.Error);
            Assert.AreEqual("Required parameter 'property' is missing or empty.", BuildOps.Settings(P("{}")).Error);
        }

        [Test]
        public void ScenesWithNoArgumentListThePathsOfTheBuildSettings()
        {
            var result = BuildOps.Scenes(P("{}"));

            Assert.AreEqual(EditorBuildSettings.scenes.Length, ((JArray)result.Data["scenes"]).Count);
        }

        [Test]
        public void PlatformWithNoTargetReportsTheActiveOne()
        {
            var result = BuildOps.Platform(P("{}"));

            Assert.AreEqual(EditorUserBuildSettings.activeBuildTarget.ToString(), (string)result.Data["target"]);
            CollectionAssert.AreEqual(new[] { "target", "target_group", "subtarget" }, ((JObject)result.Data).Properties().Select(p => p.Name));
        }

        [Test]
        public void JobsReportTheirTimesAndSizeInTheKeysTheGoldensShow()
        {
            var id = BuildOps.Run(P("{\"target\":\"android\"}")).PendingJob.JobId;
            RunQueued();

            var keys = ((JObject)BuildOps.Status(P($"{{\"job_id\":\"{id}\"}}")).Data).Properties().Select(p => p.Name);

            CollectionAssert.AreEqual(new[] { "job_id", "result", "platform", "output_path", "started_at", "duration_seconds", "completed_at", "total_size_mb", "errors", "warnings" }, keys);
        }
    }
}
