using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `comp add|remove|set`: components on a GameObject found by name, path or instance id, each change one undo step.
    /// </summary>
    internal static class ComponentOps
    {
        /// <summary>`target`, `componentType`, `searchMethod`, `properties` -> `{instanceID, componentType, componentInstanceID}`.</summary>
        public static UcliToolResult Add(JObject p)
        {
            if (!TryTarget(p, out var go, out var failure)) return failure;
            var typeName = ParamReader.TextOf(p, "componentType");
            if (string.IsNullOrEmpty(typeName)) return UcliToolResult.Fail("'componentType' parameter is required for 'add'.");
            if (!ComponentTypes.TryResolve(typeName, out var type, out var error)) return UcliToolResult.Fail(error);

            var group = Undo.GetCurrentGroup();
            Undo.IncrementCurrentGroup();
            var component = Undo.AddComponent(go, type);
            if (component == null)
            {
                Undo.CollapseUndoOperations(group);
                return UcliToolResult.Fail($"Failed to add component '{typeName}' to '{go.name}' (a component of this kind may already be there, or it cannot be added to this object).");
            }
            if (p["properties"] is JObject properties && properties.HasValues)
            {
                Undo.RecordObject(component, "Modify Component Properties");
                var errors = PropertyWriter.Apply(component, properties);
                if (errors.Count > 0)
                {
                    Undo.CollapseUndoOperations(group);
                    return UcliToolResult.Fail($"Component '{typeName}' was added to '{go.name}' but some properties failed to set.", new JObject { ["errors"] = new JArray(errors) });
                }
            }
            GameObjectOps.MarkDirty(go);
            Undo.CollapseUndoOperations(group);
            return UcliToolResult.Ok(new JObject
            {
                ["instanceID"] = ObjectIds.Of(go),
                ["componentType"] = type.FullName,
                ["componentInstanceID"] = ObjectIds.Of(component),
            }, $"Component '{typeName}' added to '{go.name}'.");
        }

        /// <summary>`target`, `componentType`, `searchMethod`, `componentIndex` -> `{instanceID}` (plus the index when one was given).</summary>
        public static UcliToolResult Remove(JObject p)
        {
            if (!TryTarget(p, out var go, out var failure)) return failure;
            var typeName = ParamReader.TextOf(p, "componentType");
            if (string.IsNullOrEmpty(typeName)) return UcliToolResult.Fail("'componentType' parameter is required for 'remove'.");
            if (!ComponentTypes.TryResolve(typeName, out var type, out var error)) return UcliToolResult.Fail(error);
            if (type == typeof(Transform) || type == typeof(RectTransform)) return UcliToolResult.Fail("Cannot remove Transform or RectTransform components.");

            var index = ParamReader.IntOf(p, "componentIndex");
            var matches = go.GetComponents(type);
            if (index.HasValue && (index.Value < 0 || index.Value >= matches.Length))
            {
                return UcliToolResult.Fail($"componentIndex {index.Value} out of range. Found {matches.Length} '{typeName}' component(s).");
            }
            if (matches.Length == 0) return UcliToolResult.Fail($"Component '{typeName}' not found on '{go.name}'.");

            var group = Undo.GetCurrentGroup();
            Undo.IncrementCurrentGroup();
            Undo.DestroyObjectImmediate(matches[index ?? 0]);
            GameObjectOps.MarkDirty(go);
            Undo.CollapseUndoOperations(group);
            var data = new JObject { ["instanceID"] = ObjectIds.Of(go) };
            if (index.HasValue) data["componentIndex"] = index.Value;
            return UcliToolResult.Ok(data, index.HasValue
                ? $"Component '{typeName}' (index {index.Value}) removed from '{go.name}'."
                : $"Component '{typeName}' removed from '{go.name}'.");
        }

        /// <summary>`target`, `componentType`, `searchMethod`, `componentIndex`, `properties` -> `{instanceID}`; when some fail, an error with `data.errors`.</summary>
        public static UcliToolResult Set(JObject p)
        {
            if (!TryTarget(p, out var go, out var failure)) return failure;
            var typeName = ParamReader.TextOf(p, "componentType");
            if (string.IsNullOrEmpty(typeName)) return UcliToolResult.Fail("'componentType' parameter is required for 'set'.");
            if (!ComponentTypes.TryResolve(typeName, out var type, out var error)) return UcliToolResult.Fail(error);
            if (!(p["properties"] is JObject properties) || !properties.HasValues) return UcliToolResult.Fail("A 'properties' object is required for 'set'.");

            var matches = go.GetComponents(type);
            var index = ParamReader.IntOf(p, "componentIndex");
            if (index.HasValue && (index.Value < 0 || index.Value >= matches.Length))
            {
                return UcliToolResult.Fail($"componentIndex {index.Value} out of range. Found {matches.Length} '{typeName}' component(s).");
            }
            if (matches.Length == 0) return UcliToolResult.Fail($"Component '{typeName}' not found on '{go.name}'.");
            var component = matches[index ?? 0];

            var group = Undo.GetCurrentGroup();
            Undo.IncrementCurrentGroup();
            Undo.RecordObject(component, $"Set property on {typeName}");
            List<string> errors = PropertyWriter.Apply(component, properties);
            EditorUtility.SetDirty(component);
            GameObjectOps.MarkDirty(go);
            Undo.CollapseUndoOperations(group);
            if (errors.Count > 0)
            {
                return UcliToolResult.Fail($"Some properties failed to set on '{typeName}': {string.Join(" ", errors)}",
                    new JObject { ["instanceID"] = ObjectIds.Of(go), ["errors"] = new JArray(errors) });
            }
            return UcliToolResult.Ok(new JObject { ["instanceID"] = ObjectIds.Of(go) }, $"Properties set on component '{typeName}' on '{go.name}'.");
        }

        private static bool TryTarget(JObject p, out GameObject go, out UcliToolResult failure)
        {
            failure = null;
            var target = ParamReader.TextOf(p, "target");
            if (string.IsNullOrEmpty(target))
            {
                go = null;
                failure = UcliToolResult.Fail("'target' parameter is required.");
                return false;
            }
            var method = ParamReader.TextOf(p, "searchMethod");
            go = TargetResolver.FindTarget(target, method);
            if (go != null) return true;
            failure = UcliToolResult.Fail(TargetResolver.NotFound(target, method));
            return false;
        }
    }
}
