using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `go find|get|components|create|modify|delete|duplicate`. Reads answer the shapes of the goldens; every change is one
    /// undo step and marks its scene dirty. A target is a name, a path, an instance id or whatever `searchMethod` says.
    /// </summary>
    internal static class GameObjectOps
    {
        public const int DefaultFindPage = 50;
        public const int MaxFindPage = 500;
        public const int DefaultComponentPage = 25;
        public const int MaxComponentPage = 100;

        // ---- reads ----

        /// <summary>`searchMethod`, `searchTerm`, `includeInactive`, `pageSize` -> `{objects: [summary], totalCount}`.</summary>
        public static UcliToolResult Find(JObject p)
        {
            var term = ParamReader.TextOf(p, "searchTerm");
            if (string.IsNullOrEmpty(term)) return UcliToolResult.Fail("'searchTerm' parameter is required.");
            var pageSize = Paging.PageSize(ParamReader.IntOf(p, "pageSize"), DefaultFindPage, MaxFindPage);
            var found = TargetResolver.Find(ParamReader.TextOf(p, "searchMethod") ?? TargetResolver.ByName, term, ParamReader.FlagOf(p, "includeInactive") ?? false);
            var objects = new JArray(found.Take(pageSize).Select(GameObjectData.Summary));
            return UcliToolResult.Ok(new JObject { ["objects"] = objects, ["totalCount"] = found.Count }, "Found GameObjects");
        }

        /// <summary>`id` -> the object's summary.</summary>
        public static UcliToolResult Get(JObject p)
        {
            if (!TryId(p, out var id, out var error)) return UcliToolResult.Fail(error);
            var go = TargetResolver.Resolve(id);
            return go == null ? UcliToolResult.Fail($"GameObject with instance ID {id} not found.") : UcliToolResult.Ok(GameObjectData.Summary(go));
        }

        /// <summary>`id`, `pageSize`, `cursor`, `includeProperties` -> the object's components, paged.</summary>
        public static UcliToolResult Components(JObject p)
        {
            if (!TryId(p, out var id, out var error)) return UcliToolResult.Fail(error);
            var go = TargetResolver.Resolve(id);
            if (go == null) return UcliToolResult.Fail($"GameObject with instance ID {id} not found.");
            var pageSize = Math.Max(1, Math.Min(ParamReader.IntOf(p, "pageSize") ?? DefaultComponentPage, MaxComponentPage));
            var cursor = Math.Max(0, ParamReader.IntOf(p, "cursor") ?? 0);
            var includeProperties = ParamReader.FlagOf(p, "includeProperties") ?? true;
            var all = go.GetComponents<Component>().Where(c => c != null).ToList();
            var page = all.Skip(cursor).Take(pageSize).ToList();
            int? next = cursor + page.Count < all.Count ? cursor + page.Count : (int?)null;
            return UcliToolResult.Ok(new JObject
            {
                ["gameObjectID"] = id,
                ["gameObjectName"] = go.name,
                ["components"] = new JArray(page.Select(c => ComponentData.Describe(c, includeProperties))),
                ["cursor"] = cursor,
                ["pageSize"] = pageSize,
                ["nextCursor"] = next,
                ["totalCount"] = all.Count,
                ["hasMore"] = next.HasValue,
                ["includeProperties"] = includeProperties,
            });
        }

        // ---- create ----

        /// <summary>`name`, `parent`, `primitiveType`, `tag`, `layer`, `position`, `rotation`, `scale`, `componentProperties`.</summary>
        public static UcliToolResult Create(JObject p)
        {
            var name = ParamReader.TextOf(p, "name");
            if (string.IsNullOrEmpty(name)) return UcliToolResult.Fail("'name' parameter is required for 'create'.");
            var primitive = ParamReader.TextOf(p, "primitiveType");
            PrimitiveType primitiveType = default;
            if (!string.IsNullOrEmpty(primitive) && !Enum.TryParse(primitive, true, out primitiveType))
            {
                return UcliToolResult.Fail($"Invalid primitive type: '{primitive}'. Valid types: {string.Join(", ", Enum.GetNames(typeof(PrimitiveType)))}");
            }
            if (!TryTransform(p, out var position, out var rotation, out var scale, out var transformError)) return UcliToolResult.Fail(transformError);

            var group = Undo.GetCurrentGroup();
            Undo.IncrementCurrentGroup();
            var go = string.IsNullOrEmpty(primitive) ? new GameObject(name) : GameObject.CreatePrimitive(primitiveType);
            go.name = name;
            var failure = Configure(go, p, position, rotation, scale);
            if (failure != null)
            {
                UnityEngine.Object.DestroyImmediate(go);
                return UcliToolResult.Fail(failure);
            }
            Undo.RegisterCreatedObjectUndo(go, $"Create GameObject '{name}'");
            Selection.activeGameObject = go;
            Undo.CollapseUndoOperations(group);
            return UcliToolResult.Ok(GameObjectData.Created(go), $"GameObject '{go.name}' created successfully in scene.");
        }

        // ---- modify ----

        /// <summary>`target`, `searchMethod`, then any of `name`, `parent`, `setActive`, `tag`, `layer`, `position`, `rotation`, `scale`, `componentProperties`.</summary>
        public static UcliToolResult Modify(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            var method = ParamReader.TextOf(p, "searchMethod");
            var go = TargetResolver.FindTarget(target, method);
            if (go == null) return UcliToolResult.Fail(TargetResolver.NotFound(target, method));
            if (!TryTransform(p, out var position, out var rotation, out var scale, out var transformError)) return UcliToolResult.Fail(transformError);

            var newName = ParamReader.TextOf(p, "name") ?? ParamReader.TextOf(p, "new_name");
            var parentToken = p["parent"];
            var setActive = ParamReader.FlagOf(p, "setActive");
            var tag = ParamReader.TextOf(p, "tag");
            var layerName = ParamReader.TextOf(p, "layer");
            var layer = -1;
            if (!string.IsNullOrEmpty(layerName))
            {
                layer = LayerMask.NameToLayer(layerName);
                if (layer == -1) return UcliToolResult.Fail($"Invalid layer specified: '{layerName}'. Use a valid layer name.");
            }
            Transform newParent = null;
            var reparent = parentToken != null;
            if (reparent && !IsEmpty(parentToken))
            {
                var parent = TargetResolver.FindTarget(parentToken.ToString(), null);
                if (parent == null) return UcliToolResult.Fail($"New parent ('{parentToken}') not found.");
                if (parent.transform.IsChildOf(go.transform)) return UcliToolResult.Fail($"Cannot parent '{go.name}' to '{parent.name}', as it would create a hierarchy loop.");
                newParent = parent.transform;
            }

            var group = Undo.GetCurrentGroup();
            Undo.IncrementCurrentGroup();
            var ownGroup = Undo.GetCurrentGroup();
            Undo.RecordObject(go.transform, "Modify GameObject Transform");
            Undo.RecordObject(go, "Modify GameObject Properties");
            var modified = false;
            if (!string.IsNullOrEmpty(newName) && go.name != newName) { go.name = newName; modified = true; }
            if (reparent && go.transform.parent != newParent)
            {
                Undo.SetTransformParent(go.transform, newParent, "Reparent GameObject");
                modified = true;
            }
            if (setActive.HasValue && go.activeSelf != setActive.Value) { go.SetActive(setActive.Value); modified = true; }
            if (tag != null)
            {
                var failure = SetTag(go, string.IsNullOrEmpty(tag) ? "Untagged" : tag);
                if (failure != null) return Abort(ownGroup, failure);
                modified = true;
            }
            if (layer >= 0 && go.layer != layer) { go.layer = layer; modified = true; }
            if (position.HasValue && go.transform.localPosition != position.Value) { go.transform.localPosition = position.Value; modified = true; }
            if (rotation.HasValue && go.transform.localEulerAngles != rotation.Value) { go.transform.localEulerAngles = rotation.Value; modified = true; }
            if (scale.HasValue && go.transform.localScale != scale.Value) { go.transform.localScale = scale.Value; modified = true; }
            var propertiesFailure = ApplyComponentProperties(go, ParamReader.Token(p, "componentProperties") as JObject, out var propertiesModified);
            if (propertiesFailure != null) return Abort(ownGroup, propertiesFailure);
            modified |= propertiesModified;

            if (!modified)
            {
                Undo.CollapseUndoOperations(group);
                return UcliToolResult.Ok(GameObjectData.Created(go), $"No modifications applied to GameObject '{go.name}'.");
            }
            MarkDirty(go);
            Undo.CollapseUndoOperations(group);
            return UcliToolResult.Ok(GameObjectData.Created(go), $"GameObject '{go.name}' modified successfully.");
        }

        // ---- delete / duplicate ----

        /// <summary>`target`, `searchMethod` -> the deleted objects' names and ids. By name, tag, layer or component it deletes every match.</summary>
        public static UcliToolResult Delete(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            var method = ParamReader.TextOf(p, "searchMethod");
            var targets = TargetResolver.FindTargets(target, method);
            if (targets.Count == 0) return UcliToolResult.Fail($"Target GameObject(s) ('{target}') not found using method '{(string.IsNullOrEmpty(method) ? "default" : method)}'.");

            var group = Undo.GetCurrentGroup();
            Undo.IncrementCurrentGroup();
            var deleted = new JArray();
            foreach (var go in targets)
            {
                if (go == null) continue;
                var scene = go.scene;
                deleted.Add(new JObject { ["name"] = go.name, ["instanceID"] = ObjectIds.Of(go) });
                Undo.DestroyObjectImmediate(go);
                if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);
            }
            Undo.CollapseUndoOperations(group);
            var message = deleted.Count == 1 ? $"GameObject '{deleted[0]["name"]}' deleted successfully." : $"{deleted.Count} GameObjects deleted successfully.";
            return UcliToolResult.Ok(deleted, message);
        }

        /// <summary>`target`, `searchMethod`, `new_name`, `parent` -> `{originalName, originalId, duplicatedObject}`.</summary>
        public static UcliToolResult Duplicate(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            var method = ParamReader.TextOf(p, "searchMethod");
            var source = TargetResolver.FindTarget(target, method);
            if (source == null) return UcliToolResult.Fail(TargetResolver.NotFound(target, method));
            var parentToken = p["parent"];
            Transform newParent = source.transform.parent;
            if (parentToken != null)
            {
                newParent = null;
                if (!IsEmpty(parentToken))
                {
                    var parent = TargetResolver.FindTarget(parentToken.ToString(), null);
                    if (parent == null) return UcliToolResult.Fail($"Parent ('{parentToken}') not found.");
                    newParent = parent.transform;
                }
            }

            var group = Undo.GetCurrentGroup();
            Undo.IncrementCurrentGroup();
            var copy = UnityEngine.Object.Instantiate(source);
            Undo.RegisterCreatedObjectUndo(copy, $"Duplicate {source.name}");
            var newName = ParamReader.TextOf(p, "new_name");
            copy.name = string.IsNullOrEmpty(newName) ? source.name.Replace("(Clone)", "").Trim() + "_Copy" : newName;
            copy.transform.SetParent(newParent, true);
            MarkDirty(copy);
            Selection.activeGameObject = copy;
            Undo.CollapseUndoOperations(group);
            return UcliToolResult.Ok(new JObject
            {
                ["originalName"] = source.name,
                ["originalId"] = ObjectIds.Of(source),
                ["duplicatedObject"] = GameObjectData.Created(copy),
            }, $"Duplicated '{source.name}' as '{copy.name}'.");
        }

        // ---- shared with ComponentOps ----

        /// <summary>Marks the scene the object lives in (or the open prefab stage) as having unsaved changes.</summary>
        public static void MarkDirty(GameObject go)
        {
            EditorUtility.SetDirty(go);
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            EditorSceneManager.MarkSceneDirty(stage != null ? stage.scene : go.scene);
        }

        /// <summary>
        /// Applies `{ "Component": { "field": value } }` to the object's components; null when everything was set, else the
        /// error. A component the object lacks is an error naming it.
        /// </summary>
        public static string ApplyComponentProperties(GameObject go, JObject map, out bool modified)
        {
            modified = false;
            if (map == null) return null;
            foreach (var entry in map.Properties())
            {
                if (!ComponentTypes.TryResolve(entry.Name, out var type, out var error)) return error;
                var component = go.GetComponent(type);
                if (component == null) return $"Component '{entry.Name}' not found on '{go.name}'.";
                if (!(entry.Value is JObject fields)) return $"Properties of '{entry.Name}' must be an object of field values.";
                Undo.RecordObject(component, $"Modify {entry.Name} Properties");
                var errors = PropertyWriter.Apply(component, fields);
                if (errors.Count > 0) return string.Join(" ", errors);
                EditorUtility.SetDirty(component);
                modified = true;
            }
            return null;
        }

        private static string Configure(GameObject go, JObject p, Vector3? position, Vector3? rotation, Vector3? scale)
        {
            var parentToken = p["parent"];
            if (parentToken != null && !IsEmpty(parentToken))
            {
                var parent = TargetResolver.FindTarget(parentToken.ToString(), null);
                if (parent == null) return $"Parent specified ('{parentToken}') but not found.";
                go.transform.SetParent(parent.transform, true);
            }
            if (position.HasValue) go.transform.localPosition = position.Value;
            if (rotation.HasValue) go.transform.localEulerAngles = rotation.Value;
            if (scale.HasValue) go.transform.localScale = scale.Value;
            var tag = ParamReader.TextOf(p, "tag");
            if (!string.IsNullOrEmpty(tag))
            {
                var failure = SetTag(go, tag);
                if (failure != null) return failure;
            }
            var layerName = ParamReader.TextOf(p, "layer");
            if (!string.IsNullOrEmpty(layerName))
            {
                var layer = LayerMask.NameToLayer(layerName);
                if (layer == -1) return $"Invalid layer specified: '{layerName}'. Use a valid layer name.";
                go.layer = layer;
            }
            var propertiesFailure = ApplyComponentProperties(go, ParamReader.Token(p, "componentProperties") as JObject, out _);
            if (propertiesFailure != null) return propertiesFailure;
            MarkDirty(go);
            return null;
        }

        /// <summary>An unknown tag is added to the project's tags first (TagManager.asset), as MCP's create and modify do.</summary>
        private static string SetTag(GameObject go, string tag)
        {
            try
            {
                if (tag != "Untagged" && !InternalEditorUtility.tags.Contains(tag)) InternalEditorUtility.AddTag(tag);
                go.tag = tag;
                return null;
            }
            catch (Exception ex)
            {
                return $"Failed to set tag to '{tag}': {ex.Message}.";
            }
        }

        /// <summary>Undoes everything recorded in the handler's own undo group (opened by IncrementCurrentGroup), then fails.</summary>
        private static UcliToolResult Abort(int ownGroup, string error)
        {
            Undo.RevertAllDownToGroup(ownGroup);
            return UcliToolResult.Fail(error);
        }

        private static bool TryTransform(JObject p, out Vector3? position, out Vector3? rotation, out Vector3? scale, out string error)
        {
            rotation = null;
            scale = null;
            if (ParamReader.TryVector3(p["position"], out position, out error) && ParamReader.TryVector3(p["rotation"], out rotation, out error)
                && ParamReader.TryVector3(p["scale"], out scale, out error))
            {
                return true;
            }
            return false;
        }

        private static bool IsEmpty(JToken token) => token.Type == JTokenType.Null || (token.Type == JTokenType.String && string.IsNullOrEmpty(token.ToString()));

        private static bool TryId(JObject p, out int id, out string error)
        {
            error = null;
            var value = ParamReader.IntOf(p, "id") ?? ParamReader.IntOf(p, "instanceID");
            id = value ?? 0;
            if (value.HasValue) return true;
            error = "'id' (the instance id) is required.";
            return false;
        }
    }
}
