using System;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Finds the component a vfx command works on, and turns a thrown error into a failed reply.</summary>
    internal static class VfxTargets
    {
        /// <summary>
        /// The <typeparamref name="T"/> on the GameObject `target` (found by `searchMethod`); `componentIndex` picks one of several.
        /// Fails with "&lt;Type&gt; not found" when the target or the component is missing.
        /// </summary>
        public static bool TryFind<T>(JObject p, out T component, out UcliToolResult failure) where T : Component
        {
            component = null;
            failure = null;
            var go = TargetResolver.FindTarget(ParamReader.TextOf(p, "target"), ParamReader.TextOf(p, "searchMethod"));
            var index = ParamReader.IntOf(p, "componentIndex");
            var name = typeof(T).Name;
            if (go == null)
            {
                failure = UcliToolResult.Fail($"{name} not found");
                return false;
            }
            if (index.HasValue)
            {
                var all = go.GetComponents<T>();
                if (index.Value < 0 || index.Value >= all.Length)
                {
                    failure = UcliToolResult.Fail($"component_index {index.Value} out of range. Found {all.Length} {name} component(s) on '{go.name}'.");
                    return false;
                }
                component = all[index.Value];
                return true;
            }
            component = go.GetComponent<T>();
            if (component != null) return true;
            failure = UcliToolResult.Fail($"{name} not found");
            return false;
        }

        /// <summary>Runs a handler; an exception it throws (a value that is no number, say) is the failure's text.</summary>
        public static BridgeToolTable.Handler Safe(BridgeToolTable.Handler handler) => p =>
        {
            try
            {
                return handler(p);
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail(ex.Message);
            }
        };

        /// <summary>The value of a param under any spelling of its key (`start_width` is `startWidth`); null when absent.</summary>
        public static JToken Get(JObject p, string key) => ParamReader.Token(p, key);

        /// <summary>The names in <paramref name="changes"/> as the "Updated: a, b" message the setters answer.</summary>
        public static UcliToolResult Updated(System.Collections.Generic.List<string> changes, string prefix = "Updated") =>
            UcliToolResult.Ok(null, $"{prefix}: {string.Join(", ", changes)}");

        /// <summary>Marks the object changed for the Editor (undo has already recorded it).</summary>
        public static void Touch(UnityEngine.Object target) => EditorUtility.SetDirty(target);
    }
}
