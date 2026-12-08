using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `anim clip-create|get-info|add-curve|set-curve|set-vector-curve|assign|add-event|remove-event`: AnimationClip assets.
    /// Curves go through <see cref="AnimationUtility.SetEditorCurve"/> so the clip stays a Mecanim clip (a legacy clip
    /// cannot be used in a blend tree).
    /// </summary>
    internal static class ClipOps
    {
        private static readonly string[] VectorSuffixes = { ".x", ".y", ".z" };

        /// <summary>`clipPath`, `name`, `length` (default 1), `frameRate` (default 60), `loop` -> a new clip asset.</summary>
        public static UcliToolResult Create(JObject p)
        {
            if (!AnimationAssets.TryPath(p, "clipPath", AnimationAssets.ClipExtension,
                    "'clipPath' is required (e.g. 'Assets/Animations/Walk.anim')", out var path, out var failure)) return failure;
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(path) != null)
            {
                return UcliToolResult.Fail($"AnimationClip already exists at '{path}'. Delete it first or use a different path.");
            }
            AnimationAssets.EnsureFolderOf(path);

            var length = AnimationParams.Float(p, "length") ?? 1f;
            var loop = ParamReader.FlagOf(p, "loop") ?? false;
            var name = ParamReader.TextOf(p, "name");
            var clip = new AnimationClip
            {
                name = string.IsNullOrEmpty(name) ? Path.GetFileNameWithoutExtension(path) : name,
                frameRate = AnimationParams.Float(p, "frameRate") ?? 60f,
            };
            ApplyLoopSettings(clip, loop, length);
            AssetDatabase.CreateAsset(clip, path);
            if (loop) SetWrapModeLoop(clip);
            AssetDatabase.SaveAssetIfDirty(clip);

            return UcliToolResult.Ok(new JObject
            {
                ["path"] = path,
                ["name"] = clip.name,
                ["length"] = length,
                ["frameRate"] = clip.frameRate,
                ["isLooping"] = loop,
            }, $"Created AnimationClip at '{path}'");
        }

        /// <summary>`clipPath` -> length, frame rate, loop flag, every curve binding and every event.</summary>
        public static UcliToolResult GetInfo(JObject p)
        {
            if (!AnimationAssets.TryLoad<AnimationClip>(p, "clipPath", "AnimationClip", out var clip, out var path, out var failure)) return failure;
            var bindings = AnimationUtility.GetCurveBindings(clip);
            var curves = new JArray();
            foreach (var binding in bindings)
            {
                var curve = AnimationUtility.GetEditorCurve(clip, binding);
                curves.Add(new JObject
                {
                    ["path"] = binding.path,
                    ["propertyName"] = binding.propertyName,
                    ["type"] = binding.type != null ? binding.type.Name : null,
                    ["keyCount"] = curve != null ? curve.length : 0,
                });
            }
            var events = AnimationUtility.GetAnimationEvents(clip);
            var eventList = new JArray();
            foreach (var animationEvent in events) eventList.Add(EventData(animationEvent));
            return UcliToolResult.Ok(new JObject
            {
                ["path"] = path,
                ["name"] = clip.name,
                ["length"] = clip.length,
                ["frameRate"] = clip.frameRate,
                ["isLooping"] = AnimationUtility.GetAnimationClipSettings(clip).loopTime,
                ["wrapMode"] = clip.wrapMode.ToString(),
                ["curveCount"] = bindings.Length,
                ["curves"] = curves,
                ["eventCount"] = events.Length,
                ["events"] = eventList,
            });
        }

        /// <summary>`clipPath`, `propertyPath`, `type` (default Transform), `relativePath`, `keys` -> keys added to the curve.</summary>
        public static UcliToolResult AddCurve(JObject p) => WriteCurve(p, true);

        /// <summary>Like <see cref="AddCurve"/>, but the curve is replaced by the given keys.</summary>
        public static UcliToolResult SetCurve(JObject p) => WriteCurve(p, false);

        /// <summary>`clipPath`, `property` (localPosition, ...), `type`, `relativePath`, `keys` of `{time, value:[x,y,z]}` -> three axis curves.</summary>
        public static UcliToolResult SetVectorCurve(JObject p)
        {
            if (!AnimationAssets.TryLoad<AnimationClip>(p, "clipPath", "AnimationClip", out var clip, out var clipPath, out var failure)) return failure;
            var property = ParamReader.TextOf(p, "property") ?? ParamReader.TextOf(p, "propertyPath");
            if (string.IsNullOrEmpty(property))
            {
                return UcliToolResult.Fail("'property' (or 'propertyPath') is required (e.g. 'localPosition', 'localEulerAngles', 'localScale')");
            }
            var typeName = ParamReader.TextOf(p, "type") ?? "Transform";
            var componentType = ResolveType(typeName);
            if (componentType == null) return UcliToolResult.Fail($"Could not resolve type '{typeName}'");
            var relativePath = ParamReader.TextOf(p, "relativePath") ?? "";

            var keys = ParamReader.Structured(p, "keys") as JArray;
            if (keys == null || keys.Count == 0) return UcliToolResult.Fail("'keys' is required. Use [{\"time\":0,\"value\":[0,1,0]},...]");

            var axes = new[] { new List<Keyframe>(), new List<Keyframe>(), new List<Keyframe>() };
            foreach (var item in keys)
            {
                var key = item as JObject;
                if (key == null) return UcliToolResult.Fail("Each key must be an object with 'time' and 'value' (Vector3 array)");
                var time = key["time"] != null ? ParamReader.RequireFloat(key["time"], "time") : 0f;
                var value = key["value"] as JArray;
                if (value == null || value.Count < 3) return UcliToolResult.Fail($"Key at time {AnimationParams.Num(time)}: 'value' must be a 3-element array [x, y, z]");
                for (var axis = 0; axis < 3; axis++) axes[axis].Add(new Keyframe(time, ParamReader.RequireFloat(value[axis], "value")));
            }

            property = CanonicalVectorProperty(property);
            Undo.RecordObject(clip, "Set Vector Curve");
            var names = new JArray();
            for (var axis = 0; axis < 3; axis++)
            {
                var propertyPath = property + VectorSuffixes[axis];
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(relativePath, componentType, propertyPath), new AnimationCurve(axes[axis].ToArray()));
                names.Add(propertyPath);
            }
            AnimationAssets.Save(clip);
            return UcliToolResult.Ok(new JObject
            {
                ["clipPath"] = clipPath,
                ["property"] = property,
                ["type"] = typeName,
                ["curves"] = names,
                ["keyframeCount"] = keys.Count,
            }, $"Set 3 curves on '{property}' ({typeName}) with {keys.Count} vector keyframes");
        }

        /// <summary>
        /// `target`, `clipPath` -> the clip on the GameObject: a legacy Animation component gets it; one with an Animator
        /// is only told where the clip is (a state has to be wired in the controller); otherwise an Animation is added.
        /// </summary>
        public static UcliToolResult Assign(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            var go = TargetResolver.FindTarget(target, ParamReader.TextOf(p, "searchMethod"));
            if (go == null) return UcliToolResult.Fail("Target GameObject not found");
            if (!AnimationAssets.TryLoad<AnimationClip>(p, "clipPath", "AnimationClip", out var clip, out var clipPath, out var failure)) return failure;

            var legacy = go.GetComponent<Animation>();
            if (legacy != null)
            {
                var warning = LegacyWarning(clip, go, AssignLegacy(legacy, clip));
                return UcliToolResult.Ok(null, $"Assigned clip '{clip.name}' to Animation component on '{go.name}'.{warning}");
            }
            if (go.GetComponent<Animator>() != null)
            {
                return UcliToolResult.Ok(null, $"GameObject '{go.name}' has an Animator component. The clip '{clip.name}' is available at '{clipPath}'. " +
                    "Assign it to an Animator Controller state via the Animator window or create an AnimatorOverrideController.");
            }
            Undo.RecordObject(go, "Add Animation Component");
            legacy = Undo.AddComponent<Animation>(go);
            var converted = AssignLegacy(legacy, clip);
            EditorUtility.SetDirty(go);
            AssetDatabase.SaveAssetIfDirty(clip);
            var added = converted ? " Warning: clip was converted to legacy and will not be usable in Mecanim/BlendTrees." : "";
            return UcliToolResult.Ok(null, $"Added Animation component and assigned clip '{clip.name}' to '{go.name}'.{added}");
        }

        /// <summary>`clipPath`, `time`, `functionName`, `stringParameter`, `floatParameter`, `intParameter` -> an event on the clip.</summary>
        public static UcliToolResult AddEvent(JObject p)
        {
            if (!AnimationAssets.TryLoad<AnimationClip>(p, "clipPath", "AnimationClip", out var clip, out var clipPath, out var failure)) return failure;
            var time = AnimationParams.Float(p, "time") ?? 0f;
            var functionName = ParamReader.TextOf(p, "functionName");
            if (string.IsNullOrEmpty(functionName)) return UcliToolResult.Fail("'functionName' is required");

            var added = new AnimationEvent
            {
                time = time,
                functionName = functionName,
                stringParameter = ParamReader.TextOf(p, "stringParameter") ?? "",
                floatParameter = AnimationParams.Float(p, "floatParameter") ?? 0f,
                intParameter = ParamReader.IntOf(p, "intParameter") ?? 0,
            };
            var events = AnimationUtility.GetAnimationEvents(clip).ToList();
            events.Add(added);
            AnimationUtility.SetAnimationEvents(clip, events.ToArray());
            AnimationAssets.Save(clip);

            var data = new JObject { ["clipPath"] = clipPath };
            foreach (var property in EventData(added).Properties()) data[property.Name] = property.Value;
            return UcliToolResult.Ok(data, $"Added event '{functionName}' at time {AnimationParams.Num(time)} to '{clipPath}'");
        }

        /// <summary>`clipPath` and either `eventIndex` or `functionName` (+ optional `time`) -> matching events removed.</summary>
        public static UcliToolResult RemoveEvent(JObject p)
        {
            if (!AnimationAssets.TryLoad<AnimationClip>(p, "clipPath", "AnimationClip", out var clip, out var clipPath, out var failure)) return failure;
            var events = AnimationUtility.GetAnimationEvents(clip).ToList();
            var before = events.Count;

            var index = ParamReader.IntOf(p, "eventIndex");
            if (index.HasValue)
            {
                if (index.Value < 0 || index.Value >= events.Count) return UcliToolResult.Fail($"Event index {index.Value} out of range (0-{events.Count - 1})");
                events.RemoveAt(index.Value);
            }
            else
            {
                var functionName = ParamReader.TextOf(p, "functionName");
                if (string.IsNullOrEmpty(functionName)) return UcliToolResult.Fail("Either 'eventIndex' or 'functionName' is required");
                var time = AnimationParams.Float(p, "time");
                events.RemoveAll(e => e.functionName == functionName && (!time.HasValue || Mathf.Approximately(e.time, time.Value)));
            }

            var removed = before - events.Count;
            if (removed == 0) return UcliToolResult.Fail("No matching events found to remove");
            AnimationUtility.SetAnimationEvents(clip, events.ToArray());
            AnimationAssets.Save(clip);
            return UcliToolResult.Ok(new JObject
            {
                ["clipPath"] = clipPath,
                ["removedCount"] = removed,
                ["remainingCount"] = events.Count,
            }, $"Removed {removed} event(s) from '{clipPath}'");
        }

        /// <summary>The clip's loop flag and stop time; used by `create` and by the presets.</summary>
        internal static void ApplyLoopSettings(AnimationClip clip, bool loop, float length)
        {
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = loop;
            settings.stopTime = length;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
        }

        /// <summary>`clip.wrapMode` is a runtime property that is not saved, so the serialized field is set instead.</summary>
        private static void SetWrapModeLoop(AnimationClip clip)
        {
            var serialized = new SerializedObject(clip);
            var wrap = serialized.FindProperty("m_WrapMode");
            if (wrap == null) return;
            wrap.intValue = (int)WrapMode.Loop;
            serialized.ApplyModifiedProperties();
        }

        private static UcliToolResult WriteCurve(JObject p, bool append)
        {
            if (!AnimationAssets.TryLoad<AnimationClip>(p, "clipPath", "AnimationClip", out var clip, out var clipPath, out var failure)) return failure;
            var propertyPath = ParamReader.TextOf(p, "propertyPath");
            if (string.IsNullOrEmpty(propertyPath)) return UcliToolResult.Fail("'propertyPath' is required (e.g. 'localPosition.x')");
            var typeName = ParamReader.TextOf(p, "type") ?? "Transform";
            var componentType = ResolveType(typeName);
            if (componentType == null) return UcliToolResult.Fail($"Could not resolve type '{typeName}'");
            var keysToken = ParamReader.Structured(p, "keys");
            if (keysToken == null) return UcliToolResult.Fail("'keys' is required");
            var keyframes = ParseKeyframes(keysToken);
            if (keyframes.Length == 0)
            {
                return UcliToolResult.Fail("Failed to parse keyframes. Use [{\"time\":0,\"value\":0},...] or [[0,0],[1,1],...]");
            }

            var binding = EditorCurveBinding.FloatCurve(ParamReader.TextOf(p, "relativePath") ?? "", componentType, propertyPath);
            AnimationCurve curve;
            if (append)
            {
                curve = AnimationUtility.GetEditorCurve(clip, binding) ?? new AnimationCurve();
                foreach (var keyframe in keyframes) curve.AddKey(keyframe);
            }
            else
            {
                curve = new AnimationCurve(keyframes);
            }
            Undo.RecordObject(clip, append ? "Add Animation Curve" : "Set Animation Curve");
            AnimationUtility.SetEditorCurve(clip, binding, curve);
            AnimationAssets.Save(clip);

            return UcliToolResult.Ok(new JObject
            {
                ["clipPath"] = clipPath,
                ["propertyPath"] = propertyPath,
                ["type"] = typeName,
                ["keyframeCount"] = curve.length,
            }, $"{(append ? "Added" : "Set")} curve on '{propertyPath}' ({typeName}) with {keyframes.Length} keyframes");
        }

        /// <summary>Keys as `[time, value]` pairs or `{time, value, inTangent, outTangent, inWeight, outWeight}` objects; others are skipped.</summary>
        internal static Keyframe[] ParseKeyframes(JToken token)
        {
            var keyframes = new List<Keyframe>();
            var array = token as JArray;
            if (array == null) return keyframes.ToArray();
            foreach (var item in array)
            {
                if (item is JArray pair && pair.Count >= 2)
                {
                    keyframes.Add(new Keyframe(ParamReader.RequireFloat(pair[0], "time"), ParamReader.RequireFloat(pair[1], "value")));
                }
                else if (item is JObject full)
                {
                    var keyframe = new Keyframe(
                        full["time"] != null ? ParamReader.RequireFloat(full["time"], "time") : 0f,
                        full["value"] != null ? ParamReader.RequireFloat(full["value"], "value") : 0f);
                    if (full["inTangent"] != null) keyframe.inTangent = ParamReader.RequireFloat(full["inTangent"], "inTangent");
                    if (full["outTangent"] != null) keyframe.outTangent = ParamReader.RequireFloat(full["outTangent"], "outTangent");
                    if (full["inWeight"] != null) keyframe.inWeight = ParamReader.RequireFloat(full["inWeight"], "inWeight");
                    if (full["outWeight"] != null) keyframe.outWeight = ParamReader.RequireFloat(full["outWeight"], "outWeight");
                    keyframes.Add(keyframe);
                }
            }
            return keyframes.ToArray();
        }

        /// <summary>A component type by short name (`Transform`, `CanvasGroup`) or full name, searched in every loaded assembly.</summary>
        internal static Type ResolveType(string name)
        {
            if (string.IsNullOrEmpty(name)) return typeof(Transform);
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var found = assembly.GetType("UnityEngine." + name, false) ?? assembly.GetType(name, false);
                if (found != null) return found;
            }
            return Type.GetType(name, false);
        }

        private static string CanonicalVectorProperty(string property)
        {
            switch (property.ToLowerInvariant())
            {
                case "localposition": return "localPosition";
                case "localeulerangles": return "localEulerAngles";
                case "localscale": return "localScale";
                default: return property;
            }
        }

        private static JObject EventData(AnimationEvent animationEvent) => new JObject
        {
            ["time"] = animationEvent.time,
            ["functionName"] = animationEvent.functionName,
            ["stringParameter"] = animationEvent.stringParameter,
            ["floatParameter"] = animationEvent.floatParameter,
            ["intParameter"] = animationEvent.intParameter,
        };

        /// <summary>Makes the clip legacy (an Animation component can only play those) and sets it on the component; true when it had to be converted.</summary>
        private static bool AssignLegacy(Animation legacy, AnimationClip clip)
        {
            var converted = !clip.legacy;
            if (converted)
            {
                var serialized = new SerializedObject(clip);
                var flag = serialized.FindProperty("m_Legacy");
                if (flag != null)
                {
                    flag.boolValue = true;
                    serialized.ApplyModifiedProperties();
                }
            }
            if (AnimationUtility.GetAnimationClipSettings(clip).loopTime) SetWrapModeLoop(clip);
            Undo.RecordObject(legacy, "Assign Animation Clip");
            legacy.clip = clip;
            legacy.AddClip(clip, clip.name);
            legacy.playAutomatically = true;
            EditorUtility.SetDirty(legacy);
            AssetDatabase.SaveAssetIfDirty(clip);
            return converted;
        }

        private static string LegacyWarning(AnimationClip clip, GameObject go, bool converted)
        {
            var warning = "";
            var events = AnimationUtility.GetAnimationEvents(clip);
            if (events.Length > 0)
            {
                warning = $" Warning: This clip has {events.Length} AnimationEvent(s) ({string.Join(", ", events.Select(e => e.functionName))}). " +
                          $"'{go.name}' must have a MonoBehaviour with matching method(s) to receive them, otherwise Unity will log 'AnimationEvent has no receiver' errors.";
            }
            if (converted) warning += " Warning: clip was converted to legacy and will not be usable in Mecanim/BlendTrees.";
            return warning;
        }
    }
}
