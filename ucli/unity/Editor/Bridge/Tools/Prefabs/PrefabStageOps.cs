using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `prefab info|create|open|save|close|stage`: a prefab asset's description, a scene object saved as a prefab, and the
    /// prefab stage (open, save, close, what is open). Closing never asks the user: unsaved stage changes are saved
    /// (`saveBeforeClose`) or dropped, since Unity's own question would block the bridge.
    /// </summary>
    internal static class PrefabStageOps
    {
        private const string PrefabExtension = ".prefab";
        private const string NoStage = "Not currently in prefab editing mode.";

        /// <summary>`prefabPath` -> `{assetPath, guid, prefabType, rootObjectName, rootComponentTypes, childCount, isVariant, parentPrefab}`.</summary>
        public static UcliToolResult Info(JObject p)
        {
            var raw = ParamReader.TextOf(p, "prefabPath");
            if (string.IsNullOrEmpty(raw)) return UcliToolResult.Fail("'prefabPath' parameter is required for get_info.");
            if (!AssetPaths.TryNormalize(raw, out var path)) return UcliToolResult.Fail($"Invalid prefab path: '{raw}'.");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) return UcliToolResult.Fail($"No prefab asset found at path '{path}'.");

            var variant = PrefabUtility.GetPrefabAssetType(prefab) == PrefabAssetType.Variant;
            string parent = null;
            if (variant)
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(prefab);
                parent = source == null ? null : AssetDatabase.GetAssetPath(source);
            }
            return UcliToolResult.Ok(new JObject
            {
                ["assetPath"] = path,
                ["guid"] = AssetDatabase.AssetPathToGUID(path),
                ["prefabType"] = PrefabUtility.GetPrefabAssetType(prefab).ToString(),
                ["rootObjectName"] = prefab.name,
                ["rootComponentTypes"] = new JArray(prefab.GetComponents<Component>().Where(c => c != null).Select(c => c.GetType().FullName)),
                ["childCount"] = CountDescendants(prefab.transform),
                ["isVariant"] = variant,
                ["parentPrefab"] = parent == null ? JValue.CreateNull() : new JValue(parent),
            }, "Successfully retrieved prefab info.");
        }

        /// <summary>
        /// `target` (an object's name, path or id), `prefabPath`, `allowOverwrite`, `unlinkIfInstance`, `searchInactive` -> the
        /// object saved as a prefab and linked to it. A taken path gets a free name unless overwriting is allowed.
        /// </summary>
        public static UcliToolResult Create(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            var raw = ParamReader.TextOf(p, "prefabPath");
            if (string.IsNullOrEmpty(target)) return UcliToolResult.Fail("'target' parameter is required for create_from_gameobject.");
            if (string.IsNullOrWhiteSpace(raw)) return UcliToolResult.Fail("'prefabPath' parameter is required for create_from_gameobject.");
            if (!AssetPaths.TryNormalize(raw, out var path)) return UcliToolResult.Fail(AssetPaths.Refusal(raw, $"Invalid prefab path (path traversal detected): '{raw}'"));
            if (!path.EndsWith(PrefabExtension, StringComparison.OrdinalIgnoreCase)) path += PrefabExtension;
            if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) return UcliToolResult.Fail($"Prefab path must be within the Assets folder. Got: '{path}'");

            var includeInactive = ParamReader.FlagOf(p, "searchInactive") ?? false;
            var overwrite = ParamReader.FlagOf(p, "allowOverwrite") ?? false;
            var unlink = ParamReader.FlagOf(p, "unlinkIfInstance") ?? false;

            var source = TargetResolver.Find(TargetResolver.ByName, target, includeInactive, 1).FirstOrDefault()
                         ?? TargetResolver.Find(TargetResolver.ByPath, target, includeInactive, 1).FirstOrDefault();
            if (source == null)
                return UcliToolResult.Fail($"GameObject '{target}' not found in the active scene or prefab stage{(includeInactive ? " (including inactive objects)" : "")}.");
            if (PrefabUtility.IsPartOfPrefabAsset(source))
                return UcliToolResult.Fail($"GameObject '{source.name}' is part of a prefab asset. Open the prefab stage to save changes instead.");

            var wasInstance = PrefabUtility.GetPrefabInstanceStatus(source) != PrefabInstanceStatus.NotAPrefab;
            if (wasInstance && !unlink)
            {
                var existing = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(source);
                return UcliToolResult.Fail($"GameObject '{source.name}' is already linked to prefab '{existing}'. Use --unlink to unlink it first, or modify the existing prefab instead.");
            }

            var existed = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path) != null;
            if (!overwrite && existed) path = AssetDatabase.GenerateUniqueAssetPath(path);
            AssetPaths.EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));

            GameObject unpacked = null;
            GameObject formerAsset = null;
            try
            {
                if (wasInstance)
                {
                    var root = PrefabUtility.GetOutermostPrefabInstanceRoot(source);
                    if (root != null)
                    {
                        formerAsset = PrefabUtility.GetCorrespondingObjectFromSource(root);
                        PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                        unpacked = root;
                    }
                }
                var persisted = PersistRuntimeMaterials(source, path);
                var instance = PrefabUtility.SaveAsPrefabAssetAndConnect(source, path, InteractionMode.AutomatedAction);
                if (instance == null)
                {
                    Relink(unpacked, formerAsset);
                    return UcliToolResult.Fail($"Failed to create prefab asset at '{path}'.");
                }
                // As MCP: the new prefab asset ends up selected, and the open undo group keeps its name (no "Select ...").
                var groupName = Undo.GetCurrentGroupName();
                Selection.activeGameObject = instance;
                Undo.SetCurrentGroupName(groupName);
                return UcliToolResult.Ok(new JObject
                {
                    ["prefabPath"] = path,
                    ["instanceId"] = ObjectIds.Of(instance),
                    ["instanceName"] = instance.name,
                    ["wasUnlinked"] = unlink && wasInstance,
                    ["wasReplaced"] = overwrite && existed,
                    ["componentCount"] = instance.GetComponents<Component>().Length,
                    ["childCount"] = instance.transform.childCount,
                    ["materialsPersisted"] = persisted,
                }, $"Prefab created at '{path}' and instance linked.");
            }
            catch (Exception ex)
            {
                Relink(unpacked, formerAsset);
                return UcliToolResult.Fail($"Error saving prefab asset: {ex.Message}");
            }
        }

        /// <summary>
        /// Puts back the prefab link an `--unlink` removed when the save then failed: the scene object is an instance of its
        /// former prefab again, its differing values kept as overrides. Nothing to do when nothing was unpacked.
        /// </summary>
        private static void Relink(GameObject unpacked, GameObject formerAsset)
        {
            if (unpacked == null || formerAsset == null || PrefabUtility.IsPartOfPrefabInstance(unpacked)) return;
            try
            {
                var settings = new ConvertToPrefabInstanceSettings
                {
                    objectMatchMode = ObjectMatchMode.ByHierarchy,
                    recordPropertyOverridesOfMatches = true,
                };
                PrefabUtility.ConvertToPrefabInstance(unpacked, formerAsset, settings, InteractionMode.AutomatedAction);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ucli prefab] Could not relink '{unpacked.name}' to its prefab after a failed save: {ex.Message}");
            }
        }

        /// <summary>`prefabPath` -> opens the prefab in the prefab stage, in isolation.</summary>
        public static UcliToolResult Open(JObject p)
        {
            var raw = ParamReader.TextOf(p, "prefabPath");
            if (string.IsNullOrWhiteSpace(raw)) return UcliToolResult.Fail("'prefabPath' parameter is required for open_prefab_stage.");
            if (!AssetPaths.TryNormalize(raw, out var path)) return UcliToolResult.Fail(AssetPaths.Refusal(raw, $"Invalid prefab path (path traversal detected): '{raw}'."));
            if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) return UcliToolResult.Fail($"Prefab path must be within the Assets folder. Got: '{path}'.");
            if (!path.EndsWith(PrefabExtension, StringComparison.OrdinalIgnoreCase)) return UcliToolResult.Fail($"Prefab path must end with '.prefab'. Got: '{path}'.");
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) return UcliToolResult.Fail($"Prefab asset not found at '{path}'.");

            try
            {
                var stage = PrefabStageUtility.OpenPrefab(path);
                var entered = stage != null && string.Equals(stage.assetPath, path, StringComparison.OrdinalIgnoreCase) && stage.prefabContentsRoot != null;
                if (!entered) return UcliToolResult.Fail($"Failed to open prefab stage for '{path}'. PrefabStageUtility.OpenPrefab did not enter the requested prefab stage.");
                return UcliToolResult.Ok(new JObject
                {
                    ["prefabPath"] = path,
                    ["openedPrefabPath"] = stage.assetPath,
                    ["rootName"] = stage.prefabContentsRoot.name,
                    ["enteredPrefabStage"] = true,
                }, $"Opened prefab stage for '{path}'.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Error opening prefab stage: {ex.Message}");
            }
        }

        /// <summary>No params -> writes the open stage's prefab asset.</summary>
        public static UcliToolResult Save(JObject p)
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage == null) return UcliToolResult.Fail(NoStage + " Open one first with `ucli prefab open`.");
            if (!TrySave(stage, out var error)) return UcliToolResult.Fail(error);
            return UcliToolResult.Ok(new JObject { ["prefabPath"] = stage.assetPath, ["saved"] = true }, $"Saved prefab stage changes for '{stage.assetPath}'.");
        }

        /// <summary>`saveBeforeClose` -> leaves the prefab stage for the main stage; without it, unsaved changes are dropped.</summary>
        public static UcliToolResult Close(JObject p)
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage == null) return UcliToolResult.Ok(null, NoStage);
            var path = stage.assetPath;
            try
            {
                if (ParamReader.FlagOf(p, "saveBeforeClose") ?? false)
                {
                    if (!TrySave(stage, out var error)) return UcliToolResult.Fail(error);
                }
                var dropped = stage.scene.isDirty;
                if (dropped) stage.ClearDirtiness(); // leaving a dirty stage makes Unity ask, and the answer would never come
                StageUtility.GoToMainStage();
                return UcliToolResult.Ok(new JObject { ["prefabPath"] = path },
                    $"Exited prefab stage for '{path}'{(dropped ? " (unsaved changes dropped)" : "")}.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Error closing prefab stage: {ex.Message}");
            }
        }

        /// <summary>No params -> `{isOpen}` and, when one is open, `{assetPath, prefabRootName, mode, isDirty}`.</summary>
        public static UcliToolResult Stage(JObject p)
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage == null) return UcliToolResult.Ok(new JObject { ["isOpen"] = false }, "No prefab stage open.");
            var root = stage.prefabContentsRoot;
            return UcliToolResult.Ok(new JObject
            {
                ["isOpen"] = true,
                ["assetPath"] = stage.assetPath,
                ["prefabRootName"] = root != null ? root.name : null,
                ["mode"] = stage.mode.ToString(),
                ["isDirty"] = stage.scene.isDirty,
            }, "Retrieved prefab stage info.");
        }

        private static bool TrySave(PrefabStage stage, out string error)
        {
            error = null;
            if (stage.prefabContentsRoot == null)
            {
                error = $"Failed to save prefab stage for '{stage.assetPath}'. The prefab contents root is missing.";
                return false;
            }
            PrefabUtility.SaveAsPrefabAsset(stage.prefabContentsRoot, stage.assetPath, out var saved);
            if (!saved)
            {
                error = $"Failed to save prefab stage for '{stage.assetPath}'. The file may be read-only or the disk may be full.";
                return false;
            }
            stage.ClearDirtiness();
            return true;
        }

        private static int CountDescendants(Transform parent)
        {
            var count = 0;
            foreach (Transform child in parent) count += 1 + CountDescendants(child);
            return count;
        }

        /// <summary>
        /// A renderer's material that lives only in memory (what `renderer.material` makes) would not survive saving: each is
        /// saved as a .mat beside the prefab (in a Materials folder) and the renderer pointed at it. Returns how many.
        /// </summary>
        private static int PersistRuntimeMaterials(GameObject root, string prefabPath)
        {
            var folder = Path.GetDirectoryName(prefabPath).Replace('\\', '/') + "/Materials";
            var persisted = 0;
            var taken = new HashSet<string>();
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                var changed = false;
                for (var slot = 0; slot < materials.Length; slot++)
                {
                    var material = materials[slot];
                    if (material == null || EditorUtility.IsPersistent(material)) continue;
                    AssetPaths.EnsureFolder(folder);
                    var stem = renderer.gameObject.name.Replace(' ', '_') + (slot > 0 ? "_slot" + slot : "") + "_mat";
                    var assetPath = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{stem}.mat");
                    if (!taken.Add(assetPath)) continue;
                    AssetDatabase.CreateAsset(UnityEngine.Object.Instantiate(material), assetPath);
                    materials[slot] = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
                    changed = true;
                    persisted++;
                }
                if (!changed) continue;
                Undo.RecordObject(renderer, "Persist runtime materials for prefab");
                renderer.sharedMaterials = materials;
                EditorUtility.SetDirty(renderer);
            }
            return persisted;
        }
    }
}
