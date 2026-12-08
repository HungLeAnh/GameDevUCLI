using System;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `anim controller-*`: AnimatorController assets (create, info, states, transitions, parameters, layers, blend trees,
    /// assign to a GameObject). Every change is saved with the controller asset only.
    /// </summary>
    internal static class ControllerOps
    {
        private const string AnyState = "AnyState";

        /// <summary>`controllerPath` -> a new controller asset with its base layer.</summary>
        public static UcliToolResult Create(JObject p)
        {
            if (!AnimationAssets.TryPath(p, "controllerPath", AnimationAssets.ControllerExtension,
                    "'controllerPath' is required (e.g. 'Assets/Animations/Player.controller')", out var path, out var failure)) return failure;
            AnimationAssets.EnsureFolderOf(path);
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(path) != null)
            {
                return UcliToolResult.Fail($"AnimatorController already exists at '{path}'. Delete it first or use a different path.");
            }
            var controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            AssetDatabase.SaveAssetIfDirty(controller);
            return UcliToolResult.Ok(new JObject
            {
                ["path"] = path,
                ["name"] = controller.name,
                ["layerCount"] = controller.layers.Length,
                ["parameterCount"] = controller.parameters.Length,
            }, $"Created AnimatorController at '{path}'");
        }

        /// <summary>`controllerPath` -> layers with their states and transitions, and the parameters.</summary>
        public static UcliToolResult GetInfo(JObject p)
        {
            if (!TryController(p, out var controller, out var failure)) return failure;
            var layers = new JArray();
            var all = controller.layers;
            for (var i = 0; i < all.Length; i++) layers.Add(AnimatorControllerData.Layer(all[i], i));
            var parameters = new JArray();
            foreach (var parameter in controller.parameters) parameters.Add(AnimatorControllerData.Parameter(parameter));
            return UcliToolResult.Ok(new JObject
            {
                ["path"] = AssetDatabase.GetAssetPath(controller),
                ["name"] = controller.name,
                ["layerCount"] = all.Length,
                ["parameterCount"] = parameters.Count,
                ["layers"] = layers,
                ["parameters"] = parameters,
            });
        }

        /// <summary>`controllerPath`, `stateName`, `layerIndex`, `clipPath`, `speed`, `isDefault` -> a state in the layer's root machine.</summary>
        public static UcliToolResult AddState(JObject p)
        {
            if (!TryController(p, out var controller, out var failure)) return failure;
            var stateName = ParamReader.TextOf(p, "stateName");
            if (string.IsNullOrEmpty(stateName)) return UcliToolResult.Fail("'stateName' is required");
            var layerIndex = ParamReader.IntOf(p, "layerIndex") ?? 0;
            var layers = controller.layers;
            if (layerIndex < 0 || layerIndex >= layers.Length)
            {
                return UcliToolResult.Fail($"Layer index {layerIndex} out of range (controller has {layers.Length} layers)");
            }
            var machine = layers[layerIndex].stateMachine;
            if (ControllerLookup.FindState(machine, stateName) != null) return UcliToolResult.Fail($"State '{stateName}' already exists in layer {layerIndex}");

            var state = machine.AddState(stateName);
            var clipText = ParamReader.TextOf(p, "clipPath");
            if (!string.IsNullOrEmpty(clipText) && AssetPaths.TryNormalize(clipText, out var clipPath))
            {
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                if (clip != null) state.motion = clip;
            }
            state.speed = AnimationParams.Float(p, "speed") ?? 1f;
            var isDefault = ParamReader.FlagOf(p, "isDefault") ?? false;
            if (isDefault) machine.defaultState = state;
            AnimationAssets.Save(controller);

            return UcliToolResult.Ok(new JObject
            {
                ["stateName"] = stateName,
                ["layerIndex"] = layerIndex,
                ["hasMotion"] = state.motion != null,
                ["speed"] = state.speed,
                ["isDefault"] = isDefault,
            }, $"Added state '{stateName}' to layer {layerIndex}");
        }

        /// <summary>
        /// `controllerPath`, `fromState` (or Any / AnyState), `toState`, `layerIndex`, `hasExitTime`, `duration`, `exitTime`,
        /// `conditions` `[{parameter, mode, threshold}]` -> a transition.
        /// </summary>
        public static UcliToolResult AddTransition(JObject p)
        {
            if (!TryController(p, out var controller, out var failure)) return failure;
            var from = ParamReader.TextOf(p, "fromState");
            var to = ParamReader.TextOf(p, "toState");
            if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to)) return UcliToolResult.Fail("'fromState' and 'toState' are required");
            var layerIndex = ParamReader.IntOf(p, "layerIndex") ?? 0;
            var layers = controller.layers;
            if (layerIndex < 0 || layerIndex >= layers.Length) return UcliToolResult.Fail($"Layer index {layerIndex} out of range");
            var machine = layers[layerIndex].stateMachine;

            var destination = ControllerLookup.FindState(machine, to);
            if (destination == null) return UcliToolResult.Fail($"State '{to}' not found in layer {layerIndex}");

            AnimatorStateTransition transition;
            if (IsAnyState(from))
            {
                transition = machine.AddAnyStateTransition(destination);
                from = AnyState;
            }
            else
            {
                var source = ControllerLookup.FindState(machine, from);
                if (source == null) return UcliToolResult.Fail($"State '{from}' not found in layer {layerIndex}");
                transition = source.AddTransition(destination);
            }

            var hasExitTime = ParamReader.FlagOf(p, "hasExitTime") ?? true;
            var duration = AnimationParams.Float(p, "duration") ?? 0.25f;
            transition.hasExitTime = hasExitTime;
            transition.duration = duration;
            transition.exitTime = AnimationParams.Float(p, "exitTime") ?? 0.75f;

            var conditionCount = 0;
            if (ParamReader.Structured(p, "conditions") is JArray conditions)
            {
                foreach (var item in conditions)
                {
                    var condition = item as JObject;
                    var parameter = condition?["parameter"]?.ToString();
                    if (string.IsNullOrEmpty(parameter)) continue;
                    var threshold = condition["threshold"] != null ? ParamReader.RequireFloat(condition["threshold"], "threshold") : 0f;
                    transition.AddCondition(ConditionMode(condition["mode"]?.ToString()), threshold, parameter);
                    conditionCount++;
                }
            }
            AnimationAssets.Save(controller);

            return UcliToolResult.Ok(new JObject
            {
                ["fromState"] = from,
                ["toState"] = to,
                ["hasExitTime"] = hasExitTime,
                ["duration"] = duration,
                ["conditionCount"] = conditionCount,
            }, $"Added transition from '{from}' to '{to}' with {conditionCount} conditions");
        }

        /// <summary>`controllerPath`, `parameterName`, `parameterType` (float|int|bool|trigger, default float), `defaultValue`.</summary>
        public static UcliToolResult AddParameter(JObject p)
        {
            if (!TryController(p, out var controller, out var failure)) return failure;
            var name = ParamReader.TextOf(p, "parameterName");
            if (string.IsNullOrEmpty(name)) return UcliToolResult.Fail("'parameterName' is required");
            var kind = (ParamReader.TextOf(p, "parameterType") ?? "float").ToLowerInvariant();
            AnimatorControllerParameterType type;
            switch (kind)
            {
                case "float": type = AnimatorControllerParameterType.Float; break;
                case "int":
                case "integer": type = AnimatorControllerParameterType.Int; break;
                case "bool":
                case "boolean": type = AnimatorControllerParameterType.Bool; break;
                case "trigger": type = AnimatorControllerParameterType.Trigger; break;
                default: return UcliToolResult.Fail($"Unknown parameter type '{kind}'. Valid: float, int, bool, trigger");
            }
            if (Array.Exists(controller.parameters, existing => existing.name == name)) return UcliToolResult.Fail($"Parameter '{name}' already exists");

            controller.AddParameter(name, type);
            var defaultValue = ParamReader.Token(p, "defaultValue");
            if (defaultValue != null)
            {
                var all = controller.parameters;
                var added = all[all.Length - 1];
                if (type == AnimatorControllerParameterType.Float) added.defaultFloat = ParamReader.RequireFloat(defaultValue, "defaultValue");
                else if (type == AnimatorControllerParameterType.Int) added.defaultInt = ParamReader.RequireInt(defaultValue, "defaultValue");
                else if (type == AnimatorControllerParameterType.Bool) added.defaultBool = ParamReader.RequireBool(defaultValue, "defaultValue");
                controller.parameters = all;
            }
            AnimationAssets.Save(controller);

            return UcliToolResult.Ok(new JObject
            {
                ["parameterName"] = name,
                ["parameterType"] = kind,
                ["totalParameters"] = controller.parameters.Length,
            }, $"Added {kind} parameter '{name}'");
        }

        /// <summary>`controllerPath`, `target` (+ `searchMethod`) -> the controller on the GameObject's Animator (added when missing).</summary>
        public static UcliToolResult Assign(JObject p)
        {
            if (!TryController(p, out var controller, out var failure)) return failure;
            var go = TargetResolver.FindTarget(ParamReader.TextOf(p, "target"), ParamReader.TextOf(p, "searchMethod"));
            if (go == null) return UcliToolResult.Fail("Target GameObject not found");
            var animator = go.GetComponent<Animator>();
            if (animator == null) animator = Undo.AddComponent<Animator>(go);
            Undo.RecordObject(animator, "Assign AnimatorController");
            animator.runtimeAnimatorController = controller;
            EditorUtility.SetDirty(go);
            AssetDatabase.SaveAssetIfDirty(controller);
            return UcliToolResult.Ok(new JObject
            {
                ["gameObject"] = go.name,
                ["controllerName"] = controller.name,
                ["controllerPath"] = AssetDatabase.GetAssetPath(controller),
            }, $"Assigned controller '{controller.name}' to '{go.name}'");
        }

        /// <summary>`controllerPath`, `layerName`, `weight` (1), `blendingMode` (override|additive) -> a new layer.</summary>
        public static UcliToolResult AddLayer(JObject p)
        {
            if (!ControllerLookup.TryController(p, out var controller, out var path, out var failure)) return failure;
            var name = ParamReader.TextOf(p, "layerName");
            if (string.IsNullOrEmpty(name)) return UcliToolResult.Fail("'layerName' is required");
            var weight = AnimationParams.Float(p, "weight") ?? 1f;
            var mode = (ParamReader.TextOf(p, "blendingMode") ?? "override").ToLowerInvariant() == "additive"
                ? AnimatorLayerBlendingMode.Additive
                : AnimatorLayerBlendingMode.Override;

            Undo.RecordObject(controller, "Add Layer");
            controller.AddLayer(name);
            var layers = controller.layers;
            var added = layers[layers.Length - 1];
            added.defaultWeight = weight;
            added.blendingMode = mode;
            layers[layers.Length - 1] = added;
            controller.layers = layers;
            AnimationAssets.Save(controller);

            return UcliToolResult.Ok(new JObject
            {
                ["controllerPath"] = path,
                ["layerName"] = name,
                ["layerIndex"] = layers.Length - 1,
                ["weight"] = weight,
                ["blendingMode"] = mode.ToString(),
            }, $"Added layer '{name}' to '{path}'");
        }

        /// <summary>`controllerPath` and `layerIndex` or `layerName` -> the layer removed (never the base layer).</summary>
        public static UcliToolResult RemoveLayer(JObject p)
        {
            if (!ControllerLookup.TryController(p, out var controller, out var path, out var failure)) return failure;
            if (!ControllerLookup.TryLayerByIndexOrName(controller, p, out var index, out var name, out failure)) return failure;
            if (index == 0)
            {
                return UcliToolResult.Fail(ParamReader.IntOf(p, "layerIndex").HasValue ? "Cannot remove base layer (index 0)" : $"Cannot remove base layer '{name}'");
            }
            Undo.RecordObject(controller, "Remove Layer");
            controller.RemoveLayer(index);
            AnimationAssets.Save(controller);
            return UcliToolResult.Ok(new JObject
            {
                ["controllerPath"] = path,
                ["layerName"] = name,
                ["layerIndex"] = index,
            }, $"Removed layer '{name}' from '{path}'");
        }

        /// <summary>`controllerPath`, `weight` and `layerIndex` or `layerName` -> the layer's default weight.</summary>
        public static UcliToolResult SetLayerWeight(JObject p)
        {
            if (!ControllerLookup.TryController(p, out var controller, out var path, out var failure)) return failure;
            if (!ControllerLookup.TryLayerByIndexOrName(controller, p, out var index, out var name, out failure)) return failure;
            var weight = AnimationParams.Float(p, "weight") ?? 1f;
            Undo.RecordObject(controller, "Set Layer Weight");
            var layers = controller.layers;
            var layer = layers[index];
            layer.defaultWeight = weight;
            layers[index] = layer;
            controller.layers = layers;
            AnimationAssets.Save(controller);
            return UcliToolResult.Ok(new JObject
            {
                ["controllerPath"] = path,
                ["layerName"] = name,
                ["layerIndex"] = index,
                ["weight"] = weight,
            }, $"Set layer '{name}' weight to {AnimationParams.Num(weight)}");
        }

        /// <summary>`controllerPath`, `stateName`, `blendParameter`, `layerIndex` -> a state whose motion is a new 1D blend tree.</summary>
        public static UcliToolResult CreateBlendTree1D(JObject p)
        {
            if (!ControllerLookup.TryController(p, out var controller, out var path, out var failure)) return failure;
            var stateName = ParamReader.TextOf(p, "stateName");
            if (string.IsNullOrEmpty(stateName)) return UcliToolResult.Fail("'stateName' is required");
            var parameter = ParamReader.TextOf(p, "blendParameter");
            if (string.IsNullOrEmpty(parameter)) return UcliToolResult.Fail("'blendParameter' is required");
            var layerIndex = ParamReader.IntOf(p, "layerIndex") ?? 0;
            if (!InRange(controller, layerIndex, out failure)) return failure;

            AddBlendTreeState(controller, layerIndex, stateName, BlendTreeType.Simple1D, parameter, null, "Create Blend Tree 1D");
            return UcliToolResult.Ok(new JObject
            {
                ["controllerPath"] = path,
                ["stateName"] = stateName,
                ["layerIndex"] = layerIndex,
                ["blendParameter"] = parameter,
                ["blendType"] = "Simple1D",
            }, $"Created 1D blend tree state '{stateName}' in '{path}'");
        }

        /// <summary>`controllerPath`, `stateName`, `blendParameterX`, `blendParameterY`, `blendType`, `layerIndex` -> a state with a 2D blend tree.</summary>
        public static UcliToolResult CreateBlendTree2D(JObject p)
        {
            if (!ControllerLookup.TryController(p, out var controller, out var path, out var failure)) return failure;
            var stateName = ParamReader.TextOf(p, "stateName");
            if (string.IsNullOrEmpty(stateName)) return UcliToolResult.Fail("'stateName' is required");
            var parameterX = ParamReader.TextOf(p, "blendParameterX");
            var parameterY = ParamReader.TextOf(p, "blendParameterY");
            if (string.IsNullOrEmpty(parameterX) || string.IsNullOrEmpty(parameterY)) return UcliToolResult.Fail("'blendParameterX' and 'blendParameterY' are required");
            var layerIndex = ParamReader.IntOf(p, "layerIndex") ?? 0;
            var type = TwoDimensionalType(ParamReader.TextOf(p, "blendType"));
            if (!InRange(controller, layerIndex, out failure)) return failure;

            AddBlendTreeState(controller, layerIndex, stateName, type, parameterX, parameterY, "Create Blend Tree 2D");
            return UcliToolResult.Ok(new JObject
            {
                ["controllerPath"] = path,
                ["stateName"] = stateName,
                ["layerIndex"] = layerIndex,
                ["blendParameterX"] = parameterX,
                ["blendParameterY"] = parameterY,
                ["blendType"] = type.ToString(),
            }, $"Created 2D blend tree state '{stateName}' in '{path}'");
        }

        /// <summary>`controllerPath`, `stateName`, `clipPath`, `layerIndex`, then `threshold` (1D) or `position` [x,y] (2D) -> a child motion.</summary>
        public static UcliToolResult AddBlendTreeChild(JObject p)
        {
            if (!ControllerLookup.TryController(p, out var controller, out var path, out var failure)) return failure;
            var stateName = ParamReader.TextOf(p, "stateName");
            if (string.IsNullOrEmpty(stateName)) return UcliToolResult.Fail("'stateName' is required");
            if (string.IsNullOrEmpty(ParamReader.TextOf(p, "clipPath"))) return UcliToolResult.Fail("'clipPath' is required");
            if (!AnimationAssets.TryLoad<AnimationClip>(p, "clipPath", "AnimationClip", out var clip, out var clipPath, out failure)) return failure;
            var layerIndex = ParamReader.IntOf(p, "layerIndex") ?? 0;
            if (!InRange(controller, layerIndex, out failure)) return failure;

            var state = ControllerLookup.FindState(controller.layers[layerIndex].stateMachine, stateName);
            if (state == null) return UcliToolResult.Fail($"State '{stateName}' not found in layer {layerIndex}");
            var tree = state.motion as BlendTree;
            if (tree == null) return UcliToolResult.Fail($"State '{stateName}' does not have a BlendTree motion");

            Undo.RecordObject(tree, "Add Blend Tree Child");
            JObject data;
            string message;
            if (tree.blendType == BlendTreeType.Simple1D)
            {
                var threshold = AnimationParams.Float(p, "threshold");
                if (!threshold.HasValue) return UcliToolResult.Fail("'threshold' is required for 1D blend trees");
                tree.AddChild(clip, threshold.Value);
                data = new JObject { ["threshold"] = threshold.Value };
                message = $"Added clip '{clip.name}' to blend tree '{stateName}' at threshold {AnimationParams.Num(threshold.Value)}";
            }
            else
            {
                var position = ParamReader.Structured(p, "position") as JArray;
                if (position == null || position.Count < 2) return UcliToolResult.Fail("'position' is required for 2D blend trees as [x, y]");
                var x = ParamReader.RequireFloat(position[0], "position");
                var y = ParamReader.RequireFloat(position[1], "position");
                tree.AddChild(clip, new Vector2(x, y));
                data = new JObject { ["position"] = new JObject { ["x"] = x, ["y"] = y } };
                message = $"Added clip '{clip.name}' to blend tree '{stateName}' at position ({AnimationParams.Num(x)}, {AnimationParams.Num(y)})";
            }
            EditorUtility.SetDirty(tree);
            AnimationAssets.Save(controller);

            var reply = new JObject { ["controllerPath"] = path, ["stateName"] = stateName, ["clipPath"] = clipPath };
            foreach (var property in data.Properties()) reply[property.Name] = property.Value;
            reply["childCount"] = tree.children.Length;
            return UcliToolResult.Ok(reply, message);
        }

        /// <summary>The controller at `controllerPath`; a missing or unknown path is named with the hint the controller commands give.</summary>
        private static bool TryController(JObject p, out AnimatorController controller, out UcliToolResult failure)
        {
            controller = null;
            failure = null;
            var raw = ParamReader.TextOf(p, "controllerPath");
            if (!string.IsNullOrEmpty(raw) && AssetPaths.TryNormalize(raw, out var path))
            {
                controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
                if (controller != null) return true;
            }
            failure = UcliToolResult.Fail($"AnimatorController not found at '{(string.IsNullOrEmpty(raw) ? "(not specified)" : raw)}'. Provide a valid 'controllerPath'.");
            return false;
        }

        private static bool InRange(AnimatorController controller, int layerIndex, out UcliToolResult failure)
        {
            failure = null;
            var count = controller.layers.Length;
            if (layerIndex >= 0 && layerIndex < count) return true;
            failure = UcliToolResult.Fail($"Layer index {layerIndex} out of range (0-{count - 1})");
            return false;
        }

        private static void AddBlendTreeState(AnimatorController controller, int layerIndex, string stateName, BlendTreeType type,
            string parameterX, string parameterY, string undoName)
        {
            Undo.RecordObject(controller, undoName);
            var state = controller.layers[layerIndex].stateMachine.AddState(stateName);
            var tree = new BlendTree { name = stateName, blendType = type, blendParameter = parameterX, hideFlags = HideFlags.HideInHierarchy };
            if (parameterY != null) tree.blendParameterY = parameterY;
            AssetDatabase.AddObjectToAsset(tree, controller);
            state.motion = tree;
            AnimationAssets.Save(controller);
        }

        private static BlendTreeType TwoDimensionalType(string text)
        {
            switch ((text ?? "simpledirectional2d").ToLowerInvariant())
            {
                case "freeformdirectional2d": return BlendTreeType.FreeformDirectional2D;
                case "freeformcartesian2d": return BlendTreeType.FreeformCartesian2D;
                default: return BlendTreeType.SimpleDirectional2D;
            }
        }

        private static bool IsAnyState(string name) =>
            string.Equals(name, "AnyState", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Any", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Any State", StringComparison.OrdinalIgnoreCase);

        private static AnimatorConditionMode ConditionMode(string text)
        {
            switch ((text ?? "greater").ToLowerInvariant())
            {
                case "less": return AnimatorConditionMode.Less;
                case "equals": return AnimatorConditionMode.Equals;
                case "notequal":
                case "not_equal": return AnimatorConditionMode.NotEqual;
                case "if":
                case "true": return AnimatorConditionMode.If;
                case "ifnot":
                case "if_not":
                case "false": return AnimatorConditionMode.IfNot;
                default: return AnimatorConditionMode.Greater;
            }
        }
    }
}
