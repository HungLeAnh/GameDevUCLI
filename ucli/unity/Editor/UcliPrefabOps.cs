using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor
{
    /// <summary>
    /// Logic of the wire types `prefab.overrides|apply|revert` (UcliOwnTools adds the action): overrides | apply | revert, on a scene prefab instance named by `path` (a
    /// hierarchy path such as /Level/Door; any object inside the instance selects the whole instance).
    /// overrides returns `{total, items}`: property edits (`Comp.prop = value`), `+component`, `-component`,
    /// `+object`, `-object`. apply / revert act on the whole instance.
    /// </summary>
    public static class UcliPrefabOps
    {

        public static UcliToolResult Run(JObject @params)
        {
            var action = UcliToolArgs.Action(@params);
            var path = @params?["path"]?.ToString();
            if (string.IsNullOrWhiteSpace(path)) return UcliToolResult.Fail("path is required");
            try
            {
                var instance = FindInstanceRoot(path, out var problem);
                return instance == null ? UcliToolResult.Fail(problem) : RunAction(action, instance, UcliToolArgs.Limit(@params));
            }
            catch (UcliPathException ex) { return UcliToolResult.Fail(ex.Message); }
        }

        private static UcliToolResult RunAction(string action, GameObject instance, int limit)
        {
            switch (action)
            {
                case "overrides": return UcliToolResult.Items(DescribeOverrides(instance), limit);
                case "apply": return Apply(instance);
                case "revert": return Revert(instance);
                default: return UcliToolResult.Fail(UcliToolArgs.UnknownAction(action, "overrides|apply|revert"));
            }
        }

        private static GameObject FindInstanceRoot(string path, out string problem)
        {
            problem = null;
            var found = UcliPath.FindGameObject(path);
            if (found == null) { problem = $"no GameObject at '{path}'"; return null; }
            if (!PrefabUtility.IsPartOfPrefabInstance(found)) { problem = $"'{path}' is not part of a prefab instance"; return null; }
            return PrefabUtility.GetOutermostPrefabInstanceRoot(found);
        }

        private static UcliToolResult Apply(GameObject instance)
        {
            PrefabUtility.ApplyPrefabInstance(instance, InteractionMode.AutomatedAction);
            return UcliToolResult.Ok(null, $"applied {UcliPath.PathOf(instance.transform)} to {AssetPathOf(instance)}");
        }

        private static UcliToolResult Revert(GameObject instance)
        {
            PrefabUtility.RevertPrefabInstance(instance, InteractionMode.AutomatedAction);
            return UcliToolResult.Ok(null, $"reverted {UcliPath.PathOf(instance.transform)} to {AssetPathOf(instance)}");
        }

        private static string AssetPathOf(GameObject instance) => AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromSource(instance));

        private static List<string> DescribeOverrides(GameObject instance)
        {
            var lines = new List<string>();
            foreach (var modification in PrefabUtility.GetPropertyModifications(instance) ?? new PropertyModification[0])
            {
                if (modification.target == null || PrefabUtility.IsDefaultOverride(modification)) continue;
                lines.Add($"{OwnerLabel(modification.target)}.{modification.propertyPath} = {ValueOf(modification)}");
            }
            foreach (var added in PrefabUtility.GetAddedComponents(instance)) lines.Add($"+component {Label(added.instanceComponent)}");
            foreach (var removed in PrefabUtility.GetRemovedComponents(instance)) lines.Add($"-component {Label(removed.assetComponent)}");
            foreach (var added in PrefabUtility.GetAddedGameObjects(instance)) lines.Add($"+object {UcliPath.PathOf(added.instanceGameObject.transform)}");
            foreach (var removed in PrefabUtility.GetRemovedGameObjects(instance)) lines.Add($"-object {removed.assetGameObject.name}");
            return lines;
        }

        private static string OwnerLabel(UnityEngine.Object target)
        {
            return target is Component component ? $"{UcliPath.PathOf(component.transform)} {component.GetType().Name}" : target.name;
        }

        private static string Label(Component component) => component == null ? "(missing)" : $"{UcliPath.PathOf(component.transform)} {component.GetType().Name}";

        private static string ValueOf(PropertyModification modification)
        {
            return modification.objectReference != null ? modification.objectReference.name : modification.value;
        }
    }
}
