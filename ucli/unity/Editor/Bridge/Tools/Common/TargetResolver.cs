using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Finds GameObjects for every command: by name, path, instance id, tag, layer or component type, in the open prefab
    /// stage when there is one, else in every open scene (the active scene first), depth first.
    /// </summary>
    internal static class TargetResolver
    {
        public const string ByName = "by_name";
        public const string ByPath = "by_path";
        public const string ById = "by_id";
        public const string ByTag = "by_tag";
        public const string ByLayer = "by_layer";
        public const string ByComponent = "by_component";

        /// <summary>All GameObjects in the searched scenes, parents before their children; inactive ones (and their subtrees) only on request.</summary>
        public static IEnumerable<GameObject> AllObjects(bool includeInactive)
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.prefabContentsRoot != null)
            {
                foreach (var go in WithDescendants(stage.prefabContentsRoot, includeInactive)) yield return go;
                yield break;
            }
            foreach (var scene in OpenScenes())
            {
                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var go in WithDescendants(root, includeInactive)) yield return go;
                }
            }
        }

        /// <summary>The root GameObjects of the searched scenes (or the prefab stage's root).</summary>
        public static IEnumerable<GameObject> Roots()
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.prefabContentsRoot != null) return new[] { stage.prefabContentsRoot };
            return OpenScenes().SelectMany(scene => scene.GetRootGameObjects());
        }

        /// <summary>The GameObjects matching <paramref name="term"/> by <paramref name="method"/>; an unknown method searches by name. <paramref name="max"/> 0 = all.</summary>
        public static List<GameObject> Find(string method, string term, bool includeInactive, int max = 0)
        {
            var found = Search(method, term, includeInactive);
            return (max > 0 ? found.Take(max) : found).ToList();
        }

        /// <summary>
        /// One target for an edit: with no <paramref name="method"/>, a number is an instance id, then a path (a trailing
        /// part of the path is enough), then a name; with one, that method. Inactive objects count.
        /// </summary>
        public static UnityEngine.GameObject FindTarget(string target, string method)
        {
            if (string.IsNullOrEmpty(target)) return null;
            if (!string.IsNullOrEmpty(method)) return Find(method, target, true, 1).FirstOrDefault();
            if (int.TryParse(target, out var id))
            {
                var byId = Find(ById, target, true, 1).FirstOrDefault();
                if (byId != null) return byId;
            }
            return AllObjects(true).FirstOrDefault(go => MatchesPath(go, target)) ?? Find(ByName, target, true, 1).FirstOrDefault();
        }

        /// <summary>Every GameObject a target names (for `go delete`): all by-name / tag / layer / component matches, else the one.</summary>
        public static List<GameObject> FindTargets(string target, string method)
        {
            if (!string.IsNullOrEmpty(method) && method != ById && method != ByPath) return Find(method, target, true);
            var one = FindTarget(target, method);
            return one == null ? new List<GameObject>() : new List<GameObject> { one };
        }

        public static string NotFound(string target, string method) =>
            $"Target GameObject ('{target}') not found using method '{(string.IsNullOrEmpty(method) ? "default" : method)}'.";

        /// <summary>The hierarchy path: ancestors' names then its own, joined by `/`.</summary>
        public static string PathOf(GameObject go)
        {
            var path = go.name;
            for (var parent = go.transform.parent; parent != null; parent = parent.parent) path = parent.name + "/" + path;
            return path;
        }

        /// <summary>The GameObject with this instance id (a scene object or a prefab asset); null when there is none.</summary>
        public static GameObject Resolve(int instanceId) => ObjectIds.Resolve(instanceId) as GameObject;

        private static IEnumerable<GameObject> Search(string method, string term, bool includeInactive)
        {
            switch (method)
            {
                case ById:
                    if (!int.TryParse(term, out var id)) return Enumerable.Empty<GameObject>();
                    var byId = Resolve(id);
                    return byId != null && byId.scene.IsValid() && (includeInactive || byId.activeInHierarchy) ? new[] { byId } : Enumerable.Empty<GameObject>();
                case ByPath:
                    return AllObjects(includeInactive).Where(go => MatchesPath(go, term));
                case ByTag:
                    return InternalEditorUtility.tags.Contains(term) ? AllObjects(includeInactive).Where(go => go.CompareTag(term)) : Enumerable.Empty<GameObject>();
                case ByLayer:
                    var layer = LayerOf(term);
                    return layer < 0 ? Enumerable.Empty<GameObject>() : AllObjects(includeInactive).Where(go => go.layer == layer);
                case ByComponent:
                    if (!ComponentTypes.TryResolve(term, out var type, out _)) return Enumerable.Empty<GameObject>();
                    return AllObjects(includeInactive).Where(go => go.GetComponent(type) != null);
                default:
                    return AllObjects(includeInactive).Where(go => go.name == term);
            }
        }

        private static int LayerOf(string term)
        {
            var named = LayerMask.NameToLayer(term);
            if (named >= 0) return named;
            return int.TryParse(term, out var number) && number >= 0 && number <= 31 ? number : -1;
        }

        private static bool MatchesPath(GameObject go, string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            var own = PathOf(go);
            return own == path || own.EndsWith("/" + path, StringComparison.Ordinal);
        }

        private static IEnumerable<Scene> OpenScenes()
        {
            var active = SceneManager.GetActiveScene();
            if (active.IsValid() && active.isLoaded) yield return active;
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && scene != active) yield return scene;
            }
        }

        private static IEnumerable<GameObject> WithDescendants(GameObject go, bool includeInactive)
        {
            if (!includeInactive && !go.activeInHierarchy) yield break;
            yield return go;
            foreach (Transform child in go.transform)
            {
                foreach (var descendant in WithDescendants(child.gameObject, includeInactive)) yield return descendant;
            }
        }
    }
}
