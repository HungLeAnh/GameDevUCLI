using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `editor state|play|pause|stop|undo|redo|tool|selection|windows`: reads and controls of the Editor itself. Main thread only.
    /// </summary>
    internal static class EditorControlOps
    {
        // ---- state ----

        public static UcliToolResult State(JObject p) => UcliToolResult.Ok(StatusOps.Snapshot(), "Retrieved editor state.");

        // ---- play mode ----

        public static UcliToolResult Play(IPlayModeControl mode)
        {
            if (mode.IsPlaying) return UcliToolResult.Ok(null, "Already in play mode.");
            mode.IsPlaying = true;
            return UcliToolResult.Ok(null, "Entered play mode.");
        }

        public static UcliToolResult Stop(IPlayModeControl mode)
        {
            if (!mode.IsPlaying) return UcliToolResult.Ok(null, "Already stopped (not in play mode).");
            mode.IsPlaying = false;
            return UcliToolResult.Ok(null, "Exited play mode.");
        }

        public static UcliToolResult Pause(IPlayModeControl mode)
        {
            if (!mode.IsPlaying) return UcliToolResult.Fail("Cannot pause/resume: Not in play mode.");
            mode.IsPaused = !mode.IsPaused;
            return UcliToolResult.Ok(null, mode.IsPaused ? "Game paused." : "Game resumed.");
        }

        // ---- undo / redo ----

        public static UcliToolResult Undo(JObject p)
        {
            var group = UnityEditor.Undo.GetCurrentGroupName();
            UnityEditor.Undo.PerformUndo();
            var message = string.IsNullOrEmpty(group) ? "Undo performed (stack may be empty)." : $"Undid: {group}";
            if (EditorApplication.isPlaying) message += " Warning: undo during play mode may have unexpected effects.";
            return UcliToolResult.Ok(new JObject
            {
                ["undone_group"] = string.IsNullOrEmpty(group) ? null : group,
                ["next_group"] = NullIfEmpty(UnityEditor.Undo.GetCurrentGroupName()),
            }, message);
        }

        public static UcliToolResult Redo(JObject p)
        {
            UnityEditor.Undo.PerformRedo();
            var message = "Redo performed.";
            if (EditorApplication.isPlaying) message += " Warning: redo during play mode may have unexpected effects.";
            return UcliToolResult.Ok(new JObject { ["current_group"] = NullIfEmpty(UnityEditor.Undo.GetCurrentGroupName()) }, message);
        }

        // ---- tool ----

        /// <summary>`toolName`: View, Move, Rotate, Scale, Rect or Transform (any case).</summary>
        public static UcliToolResult Tool(JObject p)
        {
            var name = ParamReader.TextOf(p, "toolName");
            if (string.IsNullOrWhiteSpace(name)) return UcliToolResult.Fail("'toolName' parameter required for set_active_tool.");
            if (!Enum.TryParse<UnityEditor.Tool>(name, true, out var tool))
            {
                return UcliToolResult.Fail($"Could not parse '{name}' as a standard Unity Tool (View, Move, Rotate, Scale, Rect, Transform).");
            }
            if (tool == UnityEditor.Tool.None || tool == UnityEditor.Tool.Custom || !Enum.IsDefined(typeof(UnityEditor.Tool), tool))
            {
                return UcliToolResult.Fail($"Cannot directly set tool to '{name}'. It might be None, Custom, or invalid.");
            }
            UnityEditor.Tools.current = tool;
            return UcliToolResult.Ok(null, $"Set active tool to '{tool}'.");
        }

        // ---- selection / windows ----

        public static UcliToolResult Selection(JObject p)
        {
            var active = UnityEditor.Selection.activeObject;
            return UcliToolResult.Ok(new JObject
            {
                ["activeObject"] = NameOrNull(active),
                ["activeGameObject"] = NameOrNull(UnityEditor.Selection.activeGameObject),
                ["activeTransform"] = NameOrNull(UnityEditor.Selection.activeTransform),
                ["activeInstanceID"] = active != null ? ObjectIds.Of(active) : 0,
                ["count"] = UnityEditor.Selection.count,
                ["objects"] = new JArray(UnityEditor.Selection.objects.Select(o => new JObject
                {
                    ["name"] = NameOrNull(o),
                    ["type"] = o != null ? new JValue(o.GetType().FullName) : JValue.CreateNull(),
                    ["instanceID"] = o != null ? (JToken)ObjectIds.Of(o) : JValue.CreateNull(),
                })),
                ["gameObjects"] = new JArray(UnityEditor.Selection.gameObjects.Select(go => new JObject
                {
                    ["name"] = NameOrNull(go),
                    ["instanceID"] = go != null ? (JToken)ObjectIds.Of(go) : JValue.CreateNull(),
                })),
                ["assetGUIDs"] = new JArray(UnityEditor.Selection.assetGUIDs),
            }, "Retrieved current selection details.");
        }

        private static JToken NameOrNull(UnityEngine.Object obj) => obj != null ? new JValue(obj.name) : JValue.CreateNull();

        public static UcliToolResult Windows(JObject p)
        {
            var windows = new JArray();
            foreach (var window in Resources.FindObjectsOfTypeAll<EditorWindow>())
            {
                if (window == null) continue;
                var rect = window.position;
                windows.Add(new JObject
                {
                    ["title"] = window.titleContent.text,
                    ["typeName"] = window.GetType().FullName,
                    ["isFocused"] = EditorWindow.focusedWindow == window,
                    ["position"] = new JObject { ["x"] = rect.x, ["y"] = rect.y, ["width"] = rect.width, ["height"] = rect.height },
                    ["instanceID"] = ObjectIds.Of(window),
                });
            }
            return UcliToolResult.Ok(windows, "Retrieved list of open editor windows.");
        }

        private static string NullIfEmpty(string text) => string.IsNullOrEmpty(text) ? null : text;
    }
}
