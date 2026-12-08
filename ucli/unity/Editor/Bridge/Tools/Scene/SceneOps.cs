using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `scene active|list|build|load|save|create` and the hierarchy read behind `scene tree`. Nothing here discards unsaved
    /// work: a load or create over a scene with unsaved changes is refused, never forced or saved on the user's behalf.
    /// </summary>
    internal static class SceneOps
    {
        public const string Unsaved = "Current scene has unsaved changes. Please save or discard changes before loading a new scene.";
        public const int DefaultHierarchyDepth = 2;
        public const int DefaultHierarchyPage = 200;
        public const int MaxHierarchyPage = 500;

        public static UcliToolResult Active(JObject p)
        {
            var scene = SceneManager.GetActiveScene();
            return UcliToolResult.Ok(new JObject
            {
                ["name"] = scene.name,
                ["path"] = scene.path,
                ["buildIndex"] = scene.buildIndex,
                ["isDirty"] = scene.isDirty,
                ["isLoaded"] = scene.isLoaded,
                ["rootCount"] = scene.rootCount,
            }, "Retrieved active scene information.");
        }

        public static UcliToolResult List(JObject p)
        {
            var active = SceneManager.GetActiveScene();
            var scenes = new JArray();
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                scenes.Add(new JObject
                {
                    ["name"] = scene.name,
                    ["path"] = scene.path,
                    ["buildIndex"] = scene.buildIndex,
                    ["isLoaded"] = scene.isLoaded,
                    ["isDirty"] = scene.isDirty,
                    ["isActive"] = scene == active,
                    ["rootCount"] = scene.rootCount,
                });
            }
            return UcliToolResult.Ok(new JObject { ["scenes"] = scenes }, $"Retrieved {scenes.Count} scene(s).");
        }

        public static UcliToolResult Build(JObject p)
        {
            var scenes = new JArray();
            var settings = EditorBuildSettings.scenes;
            for (var i = 0; i < settings.Length; i++)
            {
                scenes.Add(new JObject
                {
                    ["path"] = settings[i].path,
                    ["guid"] = AssetDatabase.AssetPathToGUID(settings[i].path),
                    ["enabled"] = settings[i].enabled,
                    ["buildIndex"] = i,
                });
            }
            return UcliToolResult.Ok(scenes, $"Retrieved {scenes.Count} build scene(s).");
        }

        /// <summary>`path` (a scene file), `name` (a scene's name) or `buildIndex`, and `additive` -> `{path, name}`.</summary>
        public static UcliToolResult Load(JObject p)
        {
            var additive = ParamReader.FlagOf(p, "additive") ?? false;
            var path = ParamReader.TextOf(p, "path");
            var name = ParamReader.TextOf(p, "name");
            var buildIndex = ParamReader.IntOf(p, "buildIndex");
            if (string.IsNullOrEmpty(path) && string.IsNullOrEmpty(name) && !buildIndex.HasValue)
            {
                return UcliToolResult.Fail("Give the scene to load: a 'path' (Assets/...unity), a 'name' or a 'buildIndex'.");
            }
            if (string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(name) && !TryFindByName(name, out path, out var findError)) return UcliToolResult.Fail(findError);
            if (string.IsNullOrEmpty(path) && buildIndex.HasValue)
            {
                var scenes = EditorBuildSettings.scenes;
                if (buildIndex.Value < 0 || buildIndex.Value >= scenes.Length)
                {
                    return UcliToolResult.Fail($"Invalid build index: {buildIndex.Value}. Must be between 0 and {scenes.Length - 1}.");
                }
                path = scenes[buildIndex.Value].path;
            }
            if (!TryScenePath(path, out path)) return UcliToolResult.Fail($"Scene file not found at '{ParamReader.TextOf(p, "path")}'.");
            if (!additive && AnySceneDirty()) return UcliToolResult.Fail(Unsaved);
            try
            {
                var scene = EditorSceneManager.OpenScene(path, additive ? OpenSceneMode.Additive : OpenSceneMode.Single);
                return UcliToolResult.Ok(new JObject { ["path"] = path, ["name"] = scene.name }, $"Scene '{path}' loaded successfully.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Error loading scene '{path}': {ex.Message}");
            }
        }

        /// <summary>`path` (optional: save the active scene under this path) -> `{path, name}`.</summary>
        public static UcliToolResult Save(JObject p)
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid()) return UcliToolResult.Fail("No valid scene is currently active to save.");
            var requested = ParamReader.TextOf(p, "path");
            string target;
            if (!string.IsNullOrEmpty(requested))
            {
                if (!AssetPaths.TryNormalize(requested, out target)) return UcliToolResult.Fail($"Invalid scene path '{requested}'.");
                if (!target.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) target += ".unity";
            }
            else
            {
                target = scene.path;
                if (string.IsNullOrEmpty(target))
                {
                    return UcliToolResult.Fail("Cannot save an untitled scene without providing a 'path'. Use 'scene save --path Assets/...unity'.");
                }
            }
            bool saved;
            if (target != scene.path)
            {
                AssetPaths.EnsureFolder(Path.GetDirectoryName(target)?.Replace('\\', '/') ?? "Assets");
                saved = EditorSceneManager.SaveScene(scene, target);
            }
            else
            {
                saved = EditorSceneManager.SaveScene(scene);
            }
            if (!saved) return UcliToolResult.Fail($"Failed to save scene '{scene.name}' to '{target}'.");
            return UcliToolResult.Ok(new JObject { ["path"] = target, ["name"] = scene.name }, $"Scene '{scene.name}' saved successfully to '{target}'.");
        }

        /// <summary>`name`, `path` (a folder under Assets) -> `{path}`. Makes an empty scene, saves it and opens it.</summary>
        public static UcliToolResult Create(JObject p)
        {
            var name = ParamReader.TextOf(p, "name");
            if (string.IsNullOrWhiteSpace(name)) return UcliToolResult.Fail("'name' parameter is required to create a scene.");
            var folder = ParamReader.TextOf(p, "path") ?? "Assets/Scenes";
            if (!AssetPaths.TryNormalize(folder, out folder)) return UcliToolResult.Fail($"Invalid folder '{ParamReader.TextOf(p, "path")}'.");
            var path = folder.TrimEnd('/') + "/" + (name.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) ? name : name + ".unity");
            if (File.Exists(ProjectFiles.DiskPath(path))) return UcliToolResult.Fail($"A scene already exists at '{path}'.");
            if (AnySceneDirty()) return UcliToolResult.Fail("Open scenes have unsaved changes. Please save or discard changes before creating a new scene.");
            try
            {
                AssetPaths.EnsureFolder(folder);
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                if (!EditorSceneManager.SaveScene(scene, path)) return UcliToolResult.Fail($"Failed to save the new scene to '{path}'.");
                return UcliToolResult.Ok(new JObject { ["path"] = path }, $"Scene '{name}' created at '{path}'.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Error creating scene '{path}': {ex.Message}");
            }
        }

        /// <summary>
        /// `root` (a GameObject path, else every root), `depth` (levels, default 2), `pageSize` -> `{nodes, total, truncated}`.
        /// A node is `{name, instanceID, activeSelf, componentTypes, childCount, children, moreChildren?}`. `pageSize` is one
        /// budget for the whole answer, spent level by level (every root before any child): a node whose children did not all
        /// fit says how many were left out in `moreChildren`; `truncated` says roots were left out.
        /// </summary>
        public static UcliToolResult Hierarchy(JObject p)
        {
            var depth = Math.Max(1, ParamReader.IntOf(p, "depth") ?? DefaultHierarchyDepth);
            var pageSize = Paging.PageSize(ParamReader.IntOf(p, "pageSize"), DefaultHierarchyPage, MaxHierarchyPage);
            var root = ParamReader.TextOf(p, "root");
            GameObject[] roots;
            if (string.IsNullOrEmpty(root))
            {
                roots = TargetResolver.Roots().ToArray();
            }
            else
            {
                var start = TargetResolver.FindTarget(root, TargetResolver.ByPath);
                if (start == null) return UcliToolResult.Fail($"no GameObject at '{root}'");
                roots = new[] { start };
            }
            var budget = pageSize;
            var nodes = new JArray();
            var pending = new Queue<KeyValuePair<JObject, GameObject>>();
            foreach (var go in roots.Take(budget))
            {
                var node = Node(go);
                nodes.Add(node);
                pending.Enqueue(new KeyValuePair<JObject, GameObject>(node, go));
            }
            budget -= nodes.Count;
            for (var level = 1; level < depth && pending.Count > 0; level++)
            {
                var next = new Queue<KeyValuePair<JObject, GameObject>>();
                foreach (var parent in pending)
                {
                    var transform = parent.Value.transform;
                    var children = (JArray)parent.Key["children"];
                    for (var i = 0; i < transform.childCount && budget > 0; i++, budget--)
                    {
                        var child = Node(transform.GetChild(i).gameObject);
                        children.Add(child);
                        next.Enqueue(new KeyValuePair<JObject, GameObject>(child, transform.GetChild(i).gameObject));
                    }
                    if (children.Count < transform.childCount) parent.Key["moreChildren"] = transform.childCount - children.Count;
                }
                pending = next;
            }
            return UcliToolResult.Ok(new JObject { ["nodes"] = nodes, ["total"] = roots.Length, ["truncated"] = roots.Length > nodes.Count });
        }

        private static JObject Node(GameObject go)
        {
            var transform = go.transform;
            var node = new JObject
            {
                ["name"] = go.name,
                ["instanceID"] = ObjectIds.Of(go),
                ["activeSelf"] = go.activeSelf,
                ["componentTypes"] = new JArray(go.GetComponents<Component>().Where(c => c != null).Select(c => c.GetType().Name)),
                ["childCount"] = transform.childCount,
                ["children"] = new JArray(),
            };
            return node;
        }

        private static bool AnySceneDirty()
        {
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                if (SceneManager.GetSceneAt(i).isDirty) return true;
            }
            return false;
        }

        private static bool TryScenePath(string raw, out string path)
        {
            path = null;
            if (!AssetPaths.TryNormalize(raw, out var normalised)) return false;
            if (!normalised.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) normalised += ".unity";
            if (!File.Exists(ProjectFiles.DiskPath(normalised))) return false;
            path = normalised;
            return true;
        }

        private static bool TryFindByName(string name, out string path, out string error)
        {
            path = null;
            error = null;
            var matches = AssetDatabase.FindAssets("t:Scene " + name)
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(candidate => Path.GetFileNameWithoutExtension(candidate) == name)
                .ToList();
            if (matches.Count == 1)
            {
                path = matches[0];
                return true;
            }
            error = matches.Count == 0 ? $"No scene named '{name}' in the project." : $"More than one scene is named '{name}': {string.Join(", ", matches)}. Give its path.";
            return false;
        }
    }
}
