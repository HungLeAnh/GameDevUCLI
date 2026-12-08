using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `prefab hierarchy`: every object inside a prefab asset, depth first, read from the asset's contents without opening
    /// the prefab stage. params: prefabPath. Each item: name, instanceId, path (from the root), activeSelf, childCount,
    /// componentTypes, and `prefab` {isRoot, isNestedRoot, nestingDepth, assetPath, parentPath}: a nested prefab instance
    /// names its own asset, and `parentPath` is the asset of the prefab it sits in.
    /// </summary>
    internal static class PrefabHierarchyOps
    {
        public static UcliToolResult Run(JObject parameters)
        {
            var raw = parameters?["prefabPath"]?.ToString();
            if (string.IsNullOrWhiteSpace(raw)) return UcliToolResult.Fail("'prefabPath' parameter is required for get_hierarchy.");
            if (!AssetPaths.TryNormalize(raw, out var path)) return UcliToolResult.Fail(AssetPaths.Refusal(raw, $"Invalid prefab path '{raw}'. Path traversal sequences are not allowed."));
            if (string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path))) return UcliToolResult.Fail($"Failed to load prefab contents from '{path}'.");

            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null) return UcliToolResult.Fail($"Failed to load prefab contents from '{path}'.");
            try
            {
                var items = new JArray();
                Walk(contents.transform, contents.transform, path, "", items);
                return UcliToolResult.Ok(new JObject { ["prefabPath"] = path, ["total"] = items.Count, ["items"] = items },
                    $"Successfully retrieved prefab hierarchy. Found {items.Count} objects.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        private static void Walk(Transform node, Transform root, string mainPath, string parentPath, JArray items)
        {
            var name = node.gameObject.name;
            var path = parentPath.Length == 0 ? name : parentPath + "/" + name;
            items.Add(Item(node, root, mainPath, path));
            foreach (Transform child in node) Walk(child, root, mainPath, path, items);
        }

        private static JObject Item(Transform node, Transform root, string mainPath, string path)
        {
            var go = node.gameObject;
            var isRoot = node == root;
            var isNestedRoot = PrefabUtility.IsAnyPrefabInstanceRoot(go);
            return new JObject
            {
                ["name"] = go.name,
                ["instanceId"] = ObjectIds.Of(go),
                ["path"] = path,
                ["activeSelf"] = go.activeSelf,
                ["childCount"] = node.childCount,
                ["componentTypes"] = new JArray(ComponentTypes(go)),
                ["prefab"] = new JObject
                {
                    ["isRoot"] = isRoot,
                    ["isNestedRoot"] = isNestedRoot,
                    ["nestingDepth"] = isRoot ? 0 : NestingDepth(node, root),
                    ["assetPath"] = isNestedRoot ? SourcePath(go) : mainPath,
                    ["parentPath"] = isNestedRoot && !isRoot ? EnclosingPrefabPath(node, root, mainPath) : (JToken)JValue.CreateNull(),
                },
            };
        }

        private static string[] ComponentTypes(GameObject go)
        {
            var types = new System.Collections.Generic.List<string>();
            foreach (var component in go.GetComponents<Component>())
            {
                if (component != null) types.Add(component.GetType().FullName);
            }
            return types.ToArray();
        }

        /// <summary>Nested prefab instance roots on the way from the object (itself included) up to, not including, the prefab's own root.</summary>
        private static int NestingDepth(Transform node, Transform root)
        {
            var depth = 0;
            for (var current = node; current != null && current != root; current = current.parent)
            {
                if (PrefabUtility.IsAnyPrefabInstanceRoot(current.gameObject)) depth++;
            }
            return depth;
        }

        /// <summary>The asset of the nearest nested prefab instance above the node, else the prefab being read.</summary>
        private static string EnclosingPrefabPath(Transform node, Transform root, string mainPath)
        {
            for (var current = node.parent; current != null && current != root; current = current.parent)
            {
                if (PrefabUtility.IsAnyPrefabInstanceRoot(current.gameObject)) return SourcePath(current.gameObject);
            }
            return mainPath;
        }

        private static string SourcePath(GameObject instanceRoot) =>
            AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromSource(instanceRoot));
    }
}
