using System;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `prof frame-debugger-enable|frame-debugger-disable|frame-debugger-get-events`. The Frame Debugger has no public
    /// API: its internal FrameDebuggerUtility (UnityEditorInternal, under FrameDebuggerInternal since Unity 6) is reached
    /// by reflection. Enabling opens the Frame Debugger window, which captures the events.
    /// </summary>
    internal static class FrameDebuggerOps
    {
        public const string WindowMenu = "Window/Analysis/Frame Debugger";
        public const int DefaultPageSize = 50;
        private const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly string[] EventDataFields = { "shaderName", "passName", "rtName", "rtWidth", "rtHeight", "vertexCount", "indexCount", "instanceCount", "meshName" };

        private static Type Utility =>
            OptionalPackage.Find("UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerUtility")
            ?? OptionalPackage.Find("UnityEditorInternal.FrameDebuggerUtility");

        private static Type EventDataType =>
            OptionalPackage.Find("UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerEventData")
            ?? OptionalPackage.Find("UnityEditorInternal.FrameDebuggerEventData");

        private static PropertyInfo CountProperty => Utility?.GetProperty("count", Static) ?? Utility?.GetProperty("eventsCount", Static);

        private static MethodInfo SetEnabledMethod =>
            Utility?.GetMethod("SetEnabled", Static, null, new[] { typeof(bool), typeof(int) }, null) ?? Utility?.GetMethod("SetEnabled", Static);

        public static UcliToolResult Enable(JObject p)
        {
            if (!TryAvailable(out var failure)) return failure;
            EditorApplication.ExecuteMenuItem(WindowMenu);
            if (EditorApplication.isPlaying && !EditorApplication.isPaused)
            {
                return UcliToolResult.Fail("Game must be paused before enabling Frame Debugger. Run `ucli editor pause` first, then retry frame-debugger-enable.");
            }
            try
            {
                SetEnabled(true);
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to enable Frame Debugger: {Inner(ex).Message}");
            }
            return UcliToolResult.Ok(new JObject { ["enabled"] = true, ["event_count"] = EventCount() }, "Frame Debugger enabled.");
        }

        public static UcliToolResult Disable(JObject p)
        {
            if (!TryAvailable(out var failure)) return failure;
            try
            {
                SetEnabled(false);
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Failed to disable Frame Debugger: {Inner(ex).Message}");
            }
            return UcliToolResult.Ok(new JObject { ["enabled"] = false }, "Frame Debugger disabled.");
        }

        /// <summary>`page_size` (50), `cursor` (0) -> `{events, total_events, page_size, cursor, next_cursor?}`; just `{events: [], total_events: 0}` when nothing was captured.</summary>
        public static UcliToolResult GetEvents(JObject p)
        {
            if (!TryAvailable(out var failure)) return failure;
            var pageSize = Math.Max(1, ParamReader.IntOf(p, "page_size") ?? DefaultPageSize);
            var cursor = Math.Max(0, ParamReader.IntOf(p, "cursor") ?? 0);
            var total = EventCount();
            if (total == 0)
            {
                return UcliToolResult.Ok(new JObject { ["events"] = new JArray(), ["total_events"] = 0 }, "Frame Debugger has no events. Is it enabled?");
            }
            var descriptors = Descriptors();
            var end = Math.Min(cursor + pageSize, total);
            var events = new JArray();
            for (var i = cursor; i < end; i++) events.Add(Event(i, descriptors));
            var data = new JObject { ["events"] = events, ["total_events"] = total, ["page_size"] = pageSize, ["cursor"] = cursor };
            if (end < total) data["next_cursor"] = end;
            return UcliToolResult.Ok(data, $"Frame Debugger events {cursor}-{end - 1} of {total}.");
        }

        private static bool TryAvailable(out UcliToolResult failure)
        {
            failure = CountProperty != null && SetEnabledMethod != null ? null : UcliToolResult.Fail("FrameDebuggerUtility not found via reflection.");
            return failure == null;
        }

        private static void SetEnabled(bool on)
        {
            var method = SetEnabledMethod;
            var count = method.GetParameters().Length;
            if (count == 2) method.Invoke(null, new object[] { on, 0 });
            else if (count == 1) method.Invoke(null, new object[] { on });
            else throw new InvalidOperationException($"SetEnabled has unexpected {count} parameters.");
        }

        private static int EventCount()
        {
            try
            {
                return Convert.ToInt32(CountProperty.GetValue(null));
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static Array Descriptors()
        {
            try
            {
                return Utility.GetMethod("GetFrameEvents", Static)?.Invoke(null, null) as Array;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static JObject Event(int index, Array descriptors)
        {
            var entry = new JObject { ["index"] = index };
            try
            {
                if (Utility.GetMethod("GetFrameEventInfoName", Static)?.Invoke(null, new object[] { index }) is string name) entry["name"] = name;
            }
            catch (Exception)
            {
                // the event's name is optional
            }
            if (descriptors != null && index < descriptors.Length)
            {
                var descriptor = descriptors.GetValue(index);
                AddMember(descriptor, "type", entry, "event_type");
                AddMember(descriptor, "gameObjectInstanceID", entry, "gameObjectInstanceID");
            }
            var details = EventData(index);
            if (details != null)
            {
                foreach (var field in EventDataFields) AddMember(details, field, entry, field);
            }
            return entry;
        }

        /// <summary>The event's details: Unity 6 fills an object passed in (`bool GetFrameEventData(int, data)`), older versions return one.</summary>
        private static object EventData(int index)
        {
            try
            {
                var dataType = EventDataType;
                var fill = dataType == null ? null : Utility.GetMethod("GetFrameEventData", Static, null, new[] { typeof(int), dataType }, null);
                if (fill != null)
                {
                    var arguments = new[] { index, Activator.CreateInstance(dataType) };
                    return fill.Invoke(null, arguments) is bool ok && ok ? arguments[1] : null;
                }
                var get = Utility.GetMethod("GetFrameEventData", Static, null, new[] { typeof(int) }, null);
                return get?.Invoke(null, new object[] { index });
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void AddMember(object source, string member, JObject entry, string key)
        {
            if (source == null) return;
            try
            {
                var type = source.GetType();
                var field = type.GetField(member, Instance);
                var property = field == null ? type.GetProperty(member, Instance) : null;
                var value = field != null ? field.GetValue(source) : property?.GetValue(source);
                if (value != null) entry[key] = GraphicsJson.Value(value);
            }
            catch (Exception)
            {
                // a member this Unity version lacks is left out
            }
        }

        private static Exception Inner(Exception ex) => ex is TargetInvocationException invocation && invocation.InnerException != null ? invocation.InnerException : ex;
    }
}
