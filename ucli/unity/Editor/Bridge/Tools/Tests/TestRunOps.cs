using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `test.run` (keys `mode`, `testNames`, `groupNames`, `categoryNames`, `assemblyNames`, `includeFailedTests`): starts a
    /// Test Runner run as a job and answers `pending` (poll `test.job`) with `{job_id, status, mode, include_details,
    /// include_failed_tests}`. A dirty scene outside ucli's scratch folders stops the run with an error (never saved: see TestRunGuard); dirty scratch scenes are saved first, so no save dialog blocks the run.
    /// </summary>
    internal static class TestRunOps
    {
        public const string StartedMessage = "Test job started.";
        public const double PollIntervalS = 1.0;
        public const string InPlayMode = "Cannot start a test run while the Editor is in or entering Play Mode. Stop Play Mode and try again.";

        public static UcliToolResult Run(JObject parameters) =>
            Run(parameters, TestJobStore.Editor, OpenScenes(), SaveScratchScenes);

        /// <summary>Test seam: the job store, the open scenes and the scratch-scene saver are passed in, so the refusal of a dirty scene can be tested without a real run.</summary>
        internal static UcliToolResult Run(JObject parameters, TestJobStore store, IReadOnlyList<OpenSceneInfo> scenes, Action<IReadOnlyList<OpenSceneInfo>> saveScratchScenes)
        {
            if (!TestModes.TryParse(parameters?["mode"], TestMode.EditMode, out var mode, out var error)) return UcliToolResult.Fail(error);
            if (EditorApplication.isPlayingOrWillChangePlaymode) return UcliToolResult.Fail(InPlayMode);
            if (store.IsRunning) return TestsRunning();

            var filter = new Filter
            {
                testMode = mode.Value,
                testNames = Names(parameters, "testNames"),
                groupNames = Names(parameters, "groupNames"),
                categoryNames = Names(parameters, "categoryNames"),
                assemblyNames = Names(parameters, "assemblyNames"),
            };
            var problem = TestRunGuard.Problem(scenes);
            if (problem != null) return UcliToolResult.Fail(problem);
            saveScratchScenes(scenes);
            var job = store.Start(mode.Value.ToString(), TestJobStore.Now());
            try
            {
                EditorTestRunner.Api.Execute(new ExecutionSettings(filter));
            }
            catch (Exception ex)
            {
                store.FailCurrent(ex.Message, TestJobStore.Now());
                return UcliToolResult.Fail($"Failed to start test job: {ex.Message}");
            }
            var started = new JObject
            {
                ["job_id"] = job.JobId,
                ["status"] = TestJob.Running,
                ["mode"] = job.Mode,
                ["include_details"] = false,
                ["include_failed_tests"] = TestJobOps.IncludeFailedTests(parameters),
            };
            return UcliToolResult.Pending(job.JobId, TestTools.Job, PollIntervalS, started, StartedMessage);
        }

        /// <summary>The answer while a run is going: retry later.</summary>
        public static UcliToolResult TestsRunning() =>
            UcliToolResult.Fail(RefreshOps.TestsRunning,
                new JObject { ["reason"] = RefreshOps.TestsRunning, ["retry_after_ms"] = RefreshOps.RetryAfterMs });

        /// <summary>A list of names (a JSON array, or one string); null when absent or empty, so it filters nothing.</summary>
        private static string[] Names(JObject parameters, string key)
        {
            var token = parameters?[key];
            if (token == null || token.Type == JTokenType.Null) return null;
            var names = token is JArray array ? array.Select(item => item.ToString()) : new[] { token.ToString() };
            var kept = names.Where(name => !string.IsNullOrWhiteSpace(name)).ToArray();
            return kept.Length == 0 ? null : kept;
        }

        private static List<OpenSceneInfo> OpenScenes()
        {
            var scenes = new List<OpenSceneInfo>();
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                scenes.Add(new OpenSceneInfo(scene.path, scene.isDirty));
            }
            return scenes;
        }

        private static void SaveScratchScenes(IReadOnlyList<OpenSceneInfo> scenes)
        {
            foreach (var path in TestRunGuard.ScenesToSave(scenes))
            {
                var scene = SceneManager.GetSceneByPath(path);
                if (scene.IsValid() && !EditorSceneManager.SaveScene(scene)) Debug.LogWarning($"[ucli] test run: could not save the scene {path}");
            }
        }
    }
}
