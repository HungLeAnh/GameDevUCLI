using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using UProfiler = UnityEngine.Profiling.Profiler;

namespace Ucli.Tests
{
    /// <summary>`prof *`: the profiler session, areas, counters (a pending job), object memory, snapshots and the frame debugger.</summary>
    public class ProfilerOpsTests : TempAssetTestBase
    {
        private bool _enabled;
        private bool _callstacks;
        private bool _cpu;

        private static JObject P(string json) => JObject.Parse(json);

        private static JObject Data(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (JObject)result.Data;
        }

        private static string[] Keys(JObject data) => data.Properties().Select(p => p.Name).ToArray();

        [SetUp]
        public void RememberProfiler()
        {
            _enabled = UProfiler.enabled;
            _callstacks = UProfiler.enableAllocationCallstacks;
            _cpu = UProfiler.GetAreaEnabled(ProfilerArea.CPU);
        }

        [TearDown]
        public void RestoreProfiler()
        {
            UProfiler.enableAllocationCallstacks = _callstacks;
            UProfiler.enabled = _enabled;
            UProfiler.SetAreaEnabled(ProfilerArea.CPU, _cpu);
        }

        [Test]
        public void StatusListsTheSessionAndEveryArea()
        {
            var data = Data(ProfilerSessionOps.Status(new JObject()));

            CollectionAssert.AreEqual(new[] { "enabled", "recording", "log_file", "allocation_callstacks", "areas" }, Keys(data));
            CollectionAssert.AreEqual(System.Enum.GetNames(typeof(ProfilerArea)), Keys((JObject)data["areas"]));
        }

        [Test]
        public void StartEnablesTheProfilerAndStopDisablesIt()
        {
            var started = Data(ProfilerSessionOps.Start(P("{\"enable_callstacks\":true}")));
            Assert.IsTrue(UProfiler.enabled);
            Assert.IsTrue(UProfiler.enableAllocationCallstacks);
            CollectionAssert.AreEqual(new[] { "enabled", "recording", "log_file", "allocation_callstacks" }, Keys(started));

            var stopped = Data(ProfilerSessionOps.Stop(new JObject()));
            Assert.IsFalse(UProfiler.enabled);
            Assert.IsFalse(UProfiler.enableAllocationCallstacks);
            CollectionAssert.AreEqual(new[] { "enabled", "previous_log_file" }, Keys(stopped));
        }

        [Test]
        public void StartRefusesALogFileInAFolderThatDoesNotExist()
        {
            var result = ProfilerSessionOps.Start(P("{\"log_file\":\"Z:/no/such/folder/x.raw\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("does not exist", result.Error);
        }

        [Test]
        public void SetAreasSwitchesTheNamedAreas()
        {
            var data = Data(ProfilerSessionOps.SetAreas(P($"{{\"areas\":{{\"CPU\":{(!_cpu).ToString().ToLowerInvariant()}}}}}")));

            Assert.AreEqual(!_cpu, UProfiler.GetAreaEnabled(ProfilerArea.CPU));
            Assert.AreEqual(!_cpu, (bool)data["areas"]["CPU"]);
        }

        [Test]
        public void SetAreasRefusesUnknownAreasAndNonBooleans()
        {
            var unknown = ProfilerSessionOps.SetAreas(P("{\"areas\":{\"Weather\":true}}"));
            var notBool = ProfilerSessionOps.SetAreas(P("{\"areas\":{\"CPU\":\"yes\"}}"));
            var missing = ProfilerSessionOps.SetAreas(new JObject());

            StringAssert.Contains("Weather", unknown.Error);
            StringAssert.Contains("boolean", notBool.Error);
            StringAssert.Contains("'areas'", missing.Error);
        }

        [Test]
        public void CategoriesResolveByNameInAnyCase()
        {
            Assert.IsTrue(ProfilerCategories.TryResolve("memory", out var memory, out _));
            Assert.AreEqual("Memory", memory.Name);
            Assert.IsTrue(ProfilerCategories.TryResolve("UI", out var ui, out _));
            Assert.AreEqual(Unity.Profiling.ProfilerCategory.Gui.Name, ui.Name);
            Assert.IsFalse(ProfilerCategories.TryResolve("Weather", out _, out var error));
            StringAssert.Contains("Weather", error);
            StringAssert.Contains("Render", error);
        }

        [Test]
        public void GetCountersNeedsAKnownCategory()
        {
            var missing = ProfilerCounterOps.Get(new JObject());
            var unknown = ProfilerCounterOps.Get(P("{\"category\":\"Weather\"}"));

            StringAssert.Contains("'category'", missing.Error);
            StringAssert.Contains("Weather", unknown.Error);
        }

        [Test]
        public void PollingAnUnknownCounterJobFails()
        {
            var result = ProfilerCounterOps.Get(P("{\"job_id\":\"counters-none\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("counters-none", result.Error);
        }

        [UnityTest]
        public IEnumerator GetCountersIsAJobThatAnswersAfterEditorFrames()
        {
            var started = ProfilerCounterOps.Get(P("{\"category\":\"Memory\",\"counters\":[\"Total Used Memory\",\"No Such Counter\"]}"));
            Assert.IsTrue(started.IsSuccess, started.Error);
            Assert.IsTrue(started.IsPending);
            Assert.AreEqual("prof.get-counters", started.PendingJob.PollType);

            var result = started;
            for (var i = 0; i < 50 && result.IsPending; i++)
            {
                yield return null;
                result = ProfilerCounterOps.Get(new JObject { ["job_id"] = started.PendingJob.JobId });
            }

            var data = Data(result);
            Assert.IsFalse(result.IsPending);
            CollectionAssert.AreEqual(new[] { "category", "counters" }, Keys(data));
            Assert.AreEqual("Memory", (string)data["category"]);
            var counters = (JObject)data["counters"];
            CollectionAssert.AreEqual(
                new[] { "Total Used Memory", "Total Used Memory_valid", "Total Used Memory_unit", "No Such Counter", "No Such Counter_valid", "No Such Counter_unit" },
                Keys(counters));
            Assert.IsTrue((bool)counters["Total Used Memory_valid"]);
            Assert.Greater((long)counters["Total Used Memory"], 0);
            Assert.AreEqual("Bytes", (string)counters["Total Used Memory_unit"]);
            Assert.IsFalse((bool)counters["No Such Counter_valid"]);
            Assert.AreEqual("Unknown", (string)counters["No Such Counter_unit"]);
        }

        [Test]
        public void FrameTimingAnswersWithItsFieldsOrExplainsHowToEnableIt()
        {
            var result = FrameTimingOps.Get(new JObject());

            if (!result.IsSuccess)
            {
                StringAssert.Contains("Frame Timing Stats", result.Error);
                return;
            }
            var data = (JObject)result.Data;
            Assert.AreEqual("available", Keys(data)[0]);
            if ((bool)data["available"])
            {
                CollectionAssert.AreEqual(
                    new[] { "available", "cpu_frame_time_ms", "cpu_main_thread_frame_time_ms", "cpu_main_thread_present_wait_time_ms",
                        "cpu_render_thread_frame_time_ms", "gpu_frame_time_ms", "frame_start_timestamp", "first_submit_timestamp",
                        "cpu_time_present_called", "cpu_time_frame_complete", "height_scale", "width_scale", "sync_interval" },
                    Keys(data));
            }
        }

        [Test]
        public void ObjectMemoryOfASceneObject()
        {
            var data = Data(ObjectMemoryOps.Get(P("{\"object_path\":\"UcliTestRoot\"}")));

            CollectionAssert.AreEqual(new[] { "object_name", "object_type", "size_bytes", "size_mb", "source" }, Keys(data));
            Assert.AreEqual("UcliTestRoot", (string)data["object_name"]);
            Assert.AreEqual("GameObject", (string)data["object_type"]);
            Assert.AreEqual("scene_hierarchy", (string)data["source"]);
            Assert.Greater((long)data["size_bytes"], 0);
        }

        [Test]
        public void ObjectMemoryOfAnAsset()
        {
            var path = WriteTextAsset("Notes.txt", "hello");

            var data = Data(ObjectMemoryOps.Get(new JObject { ["object_path"] = path }));

            Assert.AreEqual("asset_database", (string)data["source"]);
            Assert.AreEqual("TextAsset", (string)data["object_type"]);
        }

        [Test]
        public void ObjectMemoryNamesWhatItCouldNotFind()
        {
            var missing = ObjectMemoryOps.Get(new JObject());
            var unknown = ObjectMemoryOps.Get(P("{\"object_path\":\"NoSuchThing\"}"));

            StringAssert.Contains("'object_path'", missing.Error);
            StringAssert.Contains("NoSuchThing", unknown.Error);
        }

        [Test]
        public void ListSnapshotsReportsTheSnapFilesOfTheSearchedFolder()
        {
            File.WriteAllBytes(Path.Combine(TempFolder, "one.snap"), new byte[2048]);

            var data = Data(MemorySnapshotOps.List(new JObject { ["search_path"] = TempFolder }));

            CollectionAssert.AreEqual(new[] { "snapshots", "searched_dirs" }, Keys(data));
            CollectionAssert.AreEqual(new[] { TempFolder }, data["searched_dirs"].Select(t => (string)t).ToArray());
            var snapshot = (JObject)data["snapshots"].Single();
            CollectionAssert.AreEqual(new[] { "path", "size_bytes", "size_mb", "created" }, Keys(snapshot));
            Assert.AreEqual(2048, (long)snapshot["size_bytes"]);
        }

        [Test]
        public void CompareSnapshotsReportsTheSizeDifference()
        {
            var a = Path.Combine(TempFolder, "a.snap");
            var b = Path.Combine(TempFolder, "b.snap");
            File.WriteAllBytes(a, new byte[100]);
            File.WriteAllBytes(b, new byte[300]);

            var data = Data(MemorySnapshotOps.Compare(new JObject { ["snapshot_a"] = a, ["snapshot_b"] = b }));

            CollectionAssert.AreEqual(new[] { "snapshot_a", "snapshot_b", "delta", "note" }, Keys(data));
            Assert.AreEqual(200, (long)data["delta"]["size_delta_bytes"]);
        }

        [Test]
        public void CompareSnapshotsNamesAMissingFile()
        {
            var result = MemorySnapshotOps.Compare(P("{\"snapshot_a\":\"Assets/__ucli_live/none_a.snap\",\"snapshot_b\":\"Assets/__ucli_live/none_b.snap\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("none_a.snap", result.Error);
        }

        [Test]
        public void PollingAnUnknownSnapshotJobFails()
        {
            var result = MemorySnapshotOps.Take(P("{\"job_id\":\"snapshot-none\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("snapshot-none", result.Error);
        }

        [Test]
        public void FrameDebuggerDisableAndEventsWhenNothingWasCaptured()
        {
            var disabled = FrameDebuggerOps.Disable(new JObject());
            if (!disabled.IsSuccess)
            {
                StringAssert.Contains("FrameDebuggerUtility", disabled.Error);
                return;
            }
            CollectionAssert.AreEqual(new[] { "enabled" }, Keys((JObject)disabled.Data));

            var events = Data(FrameDebuggerOps.GetEvents(P("{\"page_size\":3}")));
            CollectionAssert.AreEqual(new[] { "events", "total_events" }, Keys(events));
            Assert.AreEqual(0, (int)events["total_events"]);
        }
    }
}
