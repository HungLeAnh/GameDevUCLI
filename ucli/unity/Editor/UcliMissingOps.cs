using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ucli.Editor
{
    /// <summary>
    /// Logic of the bridge tool `ucli_missing`: scan. params: scope (`scene` = every loaded scene, default; `prefabs` = prefab
    /// assets under `path`), path (folder, for prefabs), limit.
    /// Returns `{total, items}`; lines are `/path Comp.field`, or `/path (missing script)`; prefab lines are
    /// prefixed with `Assets/x.prefab:`.
    /// </summary>
    public static class UcliMissingOps
    {

        public static UcliToolResult Run(JObject @params)
        {
            @params = UcliToolArgs.Normalize(@params);
            var action = UcliToolArgs.Action(@params, "scan");
            if (action != "scan") return UcliToolResult.Fail(UcliToolArgs.UnknownAction(action, "scan"));
            var scope = (@params["scope"]?.ToString() ?? "scene").ToLowerInvariant();
            var limit = UcliToolArgs.Limit(@params);
            switch (scope)
            {
                case "scene": return UcliToolResult.Items(ScanLoadedScenes(), limit);
                case "prefabs": return ScanPrefabs(@params["path"]?.ToString(), limit);
                default: return UcliToolResult.Fail($"unknown scope '{scope}' (scene|prefabs)");
            }
        }

        private static List<string> ScanLoadedScenes()
        {
            var lines = new List<string>();
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects()) UcliMissingScanner.Scan(root, "", lines);
            }
            return lines;
        }

        private static UcliToolResult ScanPrefabs(string folder, int limit)
        {
            if (string.IsNullOrWhiteSpace(folder)) return UcliToolResult.Fail("path is required for scope=prefabs");
            if (!AssetDatabase.IsValidFolder(folder)) return UcliToolResult.Fail($"no folder at '{folder}'");
            var lines = new List<string>();
            var paths = AssetDatabase.FindAssets("t:Prefab", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath);
            foreach (var path in paths)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab != null) UcliMissingScanner.Scan(prefab, path + ":", lines);
            }
            return UcliToolResult.Items(lines, limit);
        }
    }
}
