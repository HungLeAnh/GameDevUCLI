using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `status`: the Editor's state as one snapshot (`editor_state@2` shape: unity, editor, activity, compilation,
    /// assets, tests, transport, settings), what `ucli status` renders as its one line. Main thread only.
    /// </summary>
    internal static class StatusOps
    {
        public const string SchemaVersion = "unity-mcp/editor_state@2"; // a value ucli's users already read
        public const int BatchMaxCommands = 25; // bridge.batch's per-request limit
        private const string RetrievedMessage = "Retrieved editor state.";

        private static long _sequence;
        private static string _lastPhase;
        private static long _phaseSinceUnixMs;

        public static UcliToolResult Status(JObject parameters) => UcliToolResult.Ok(Snapshot(), RetrievedMessage);

        public static JObject Snapshot()
        {
            var now = EditorActivity.NowUnixMs();
            var phase = ActivityPhase();
            if (phase != _lastPhase)
            {
                _lastPhase = phase;
                _phaseSinceUnixMs = now;
            }
            return new JObject
            {
                ["schema_version"] = SchemaVersion,
                ["observed_at_unix_ms"] = now,
                ["sequence"] = ++_sequence,
                ["unity"] = Unity(),
                ["editor"] = EditorPart(),
                ["activity"] = new JObject
                {
                    ["phase"] = phase, ["since_unix_ms"] = _phaseSinceUnixMs, ["reasons"] = new JArray("tick"),
                },
                ["compilation"] = Compilation(),
                ["assets"] = Assets(),
                ["tests"] = Tests(),
                ["transport"] = new JObject { ["unity_bridge_connected"] = null, ["last_message_unix_ms"] = null },
                ["settings"] = new JObject { ["batch_execute_max_commands"] = BatchMaxCommands },
            };
        }

        private static string ActivityPhase()
        {
            if (EditorActivity.IsCompiling) return "compiling";
            if (EditorApplication.isUpdating) return "asset_import";
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "playmode_transition";
            return "idle";
        }

        private static JObject Unity() => new JObject
        {
            ["instance_id"] = null,
            ["unity_version"] = Application.unityVersion,
            ["project_id"] = null,
            ["platform"] = Application.platform.ToString(),
            ["is_batch_mode"] = Application.isBatchMode,
        };

        private static JObject EditorPart()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var path = string.IsNullOrEmpty(scene.path) ? null : scene.path;
            return new JObject
            {
                ["is_focused"] = InternalEditorUtility.isApplicationActive,
                ["play_mode"] = new JObject
                {
                    ["is_playing"] = EditorApplication.isPlaying,
                    ["is_paused"] = EditorApplication.isPaused,
                    ["is_changing"] = EditorApplication.isPlayingOrWillChangePlaymode,
                },
                ["active_scene"] = new JObject
                {
                    ["path"] = path,
                    ["guid"] = path == null ? null : AssetDatabase.AssetPathToGUID(path),
                    ["name"] = scene.name ?? "",
                },
            };
        }

        private static JObject Compilation() => new JObject
        {
            ["is_compiling"] = EditorActivity.IsCompiling,
            ["is_domain_reload_pending"] = false,
            ["last_compile_started_unix_ms"] = EditorActivity.CompileStartedUnixMs,
            ["last_compile_finished_unix_ms"] = EditorActivity.CompileFinishedUnixMs,
            ["last_domain_reload_before_unix_ms"] = EditorActivity.BeforeDomainReloadUnixMs,
            ["last_domain_reload_after_unix_ms"] = EditorActivity.DomainLoadedUnixMs,
        };

        private static JObject Assets() => new JObject
        {
            ["is_updating"] = EditorApplication.isUpdating,
            ["external_changes_dirty"] = false,
            ["external_changes_last_seen_unix_ms"] = null,
            ["external_changes_dirty_since_unix_ms"] = null,
            ["external_changes_last_cleared_unix_ms"] = null,
            ["refresh"] = new JObject
            {
                ["is_refresh_in_progress"] = false,
                ["last_refresh_requested_unix_ms"] = null,
                ["last_refresh_finished_unix_ms"] = null,
            },
        };

        /// <summary>Test runs are tracked from Slice 4 (`test.run`); until then nothing is reported running.</summary>
        private static JObject Tests() => new JObject
        {
            ["is_running"] = false,
            ["mode"] = null,
            ["current_job_id"] = null,
            ["started_unix_ms"] = null,
            ["started_by"] = "unknown",
            ["last_run"] = null,
        };
    }
}
