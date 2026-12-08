using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `anim animator-get-info|get-parameter|play|crossfade|set-parameter|set-speed|set-enabled`: one scene Animator,
    /// found by `target` (and `searchMethod`). In Edit mode the runtime setters do nothing, so `set-parameter` changes the
    /// controller asset's default value instead.
    /// </summary>
    internal static class AnimatorOps
    {
        public const float DefaultCrossfadeSeconds = 0.25f;
        private const int AllLayers = -1;

        /// <summary>`target` -> the Animator's settings, parameters, layers and the controller's clips.</summary>
        public static UcliToolResult GetInfo(JObject p)
        {
            if (!TryAnimator(p, out var go, out var animator, out var failure)) return failure;
            var controller = animator.runtimeAnimatorController;
            var info = new JObject
            {
                ["gameObject"] = go.name,
                ["enabled"] = animator.enabled,
                ["speed"] = animator.speed,
                ["hasController"] = controller != null,
                ["controllerName"] = ParamReader.TextOrNull(controller != null ? controller.name : null),
                ["applyRootMotion"] = animator.applyRootMotion,
                ["updateMode"] = animator.updateMode.ToString(),
                ["cullingMode"] = animator.cullingMode.ToString(),
                ["parameterCount"] = animator.parameterCount,
                ["layerCount"] = animator.layerCount,
                ["parameters"] = Parameters(animator),
                ["layers"] = Layers(animator),
                ["clips"] = Clips(controller),
            };
            return UcliToolResult.Ok(info);
        }

        /// <summary>`target`, `parameterName` -> `{name, type, value}` of that parameter.</summary>
        public static UcliToolResult GetParameter(JObject p)
        {
            if (!TryAnimator(p, out _, out var animator, out var failure)) return failure;
            var name = ParamReader.TextOf(p, "parameterName");
            if (string.IsNullOrEmpty(name)) return UcliToolResult.Fail("'parameterName' is required");
            if (!TryFindParameter(animator, name, out var parameter)) return UcliToolResult.Fail($"Parameter '{name}' not found on Animator");
            return UcliToolResult.Ok(new JObject
            {
                ["name"] = parameter.name,
                ["type"] = parameter.type.ToString(),
                ["value"] = CurrentValue(animator, parameter),
            });
        }

        /// <summary>`target`, `stateName`, `layer` (default: the first layer that has the state) -> the state plays.</summary>
        public static UcliToolResult Play(JObject p)
        {
            if (!TryAnimatorAndState(p, out var go, out var animator, out var stateName, out var failure)) return failure;
            Undo.RecordObject(animator, "Play Animation State");
            animator.Play(stateName, ParamReader.IntOf(p, "layer") ?? AllLayers);
            return UcliToolResult.Ok(null, $"Playing state '{stateName}' on '{go.name}'");
        }

        /// <summary>`target`, `stateName`, `duration` (seconds, default 0.25), `layer` -> a crossfade to the state.</summary>
        public static UcliToolResult Crossfade(JObject p)
        {
            if (!TryAnimatorAndState(p, out var go, out var animator, out var stateName, out var failure)) return failure;
            var duration = AnimationParams.Float(p, "duration") ?? DefaultCrossfadeSeconds;
            Undo.RecordObject(animator, "Crossfade Animation State");
            animator.CrossFade(stateName, duration, ParamReader.IntOf(p, "layer") ?? AllLayers);
            return UcliToolResult.Ok(null, $"Crossfading to '{stateName}' over {AnimationParams.Num(duration)}s on '{go.name}'");
        }

        /// <summary>`target`, `parameterName`, `parameterType` (float|int|bool|trigger, default: the parameter's own), `value`.</summary>
        public static UcliToolResult SetParameter(JObject p)
        {
            if (!TryAnimator(p, out var go, out var animator, out var failure)) return failure;
            var name = ParamReader.TextOf(p, "parameterName");
            if (string.IsNullOrEmpty(name)) return UcliToolResult.Fail("'parameterName' is required");
            var kind = ParamReader.TextOf(p, "parameterType")?.ToLowerInvariant();
            if (string.IsNullOrEmpty(kind))
            {
                if (!TryFindParameter(animator, name, out var declared))
                {
                    return UcliToolResult.Fail($"Parameter '{name}' not found. Specify 'parameterType' explicitly or check the parameter name.");
                }
                kind = declared.type.ToString().ToLowerInvariant();
            }
            var value = ParamReader.Token(p, "value");
            return Application.isPlaying ? SetRuntimeParameter(animator, name, kind, value) : SetDefaultParameter(go, animator, name, kind, value);
        }

        /// <summary>`target`, `speed` (default 1) -> the Animator's playback speed.</summary>
        public static UcliToolResult SetSpeed(JObject p)
        {
            if (!TryAnimator(p, out var go, out var animator, out var failure)) return failure;
            var speed = AnimationParams.Float(p, "speed") ?? 1f;
            Undo.RecordObject(animator, "Set Animator Speed");
            animator.speed = speed;
            return UcliToolResult.Ok(null, $"Set animator speed to {AnimationParams.Num(speed)} on '{go.name}'");
        }

        /// <summary>`target`, `enabled` (default true) -> the Animator component switched on or off.</summary>
        public static UcliToolResult SetEnabled(JObject p)
        {
            if (!TryAnimator(p, out var go, out var animator, out var failure)) return failure;
            var enabled = ParamReader.FlagOf(p, "enabled") ?? true;
            Undo.RecordObject(animator, "Set Animator Enabled");
            animator.enabled = enabled;
            return UcliToolResult.Ok(null, $"Animator {(enabled ? "enabled" : "disabled")} on '{go.name}'");
        }

        private static bool TryAnimator(JObject p, out GameObject go, out Animator animator, out UcliToolResult failure)
        {
            animator = null;
            failure = null;
            var target = ParamReader.TextOf(p, "target");
            var method = ParamReader.TextOf(p, "searchMethod");
            go = TargetResolver.FindTarget(target, method);
            if (go == null)
            {
                failure = UcliToolResult.Fail(string.IsNullOrEmpty(target) ? "'target' is required" : TargetResolver.NotFound(target, method));
                return false;
            }
            animator = go.GetComponent<Animator>();
            if (animator != null) return true;
            failure = UcliToolResult.Fail($"No Animator component on '{go.name}'");
            return false;
        }

        private static bool TryAnimatorAndState(JObject p, out GameObject go, out Animator animator, out string stateName, out UcliToolResult failure)
        {
            stateName = null;
            if (!TryAnimator(p, out go, out animator, out failure)) return false;
            stateName = ParamReader.TextOf(p, "stateName");
            if (!string.IsNullOrEmpty(stateName)) return true;
            failure = UcliToolResult.Fail("'stateName' is required");
            return false;
        }

        private static bool TryFindParameter(Animator animator, string name, out AnimatorControllerParameter found)
        {
            for (var i = 0; i < animator.parameterCount; i++)
            {
                var parameter = animator.GetParameter(i);
                if (parameter.name != name) continue;
                found = parameter;
                return true;
            }
            found = null;
            return false;
        }

        private static JToken CurrentValue(Animator animator, AnimatorControllerParameter parameter)
        {
            switch (parameter.type)
            {
                case AnimatorControllerParameterType.Float: return animator.GetFloat(parameter.name);
                case AnimatorControllerParameterType.Int: return animator.GetInteger(parameter.name);
                case AnimatorControllerParameterType.Bool:
                case AnimatorControllerParameterType.Trigger: return animator.GetBool(parameter.name);
                default: return JValue.CreateNull();
            }
        }

        private static JArray Parameters(Animator animator)
        {
            var parameters = new JArray();
            for (var i = 0; i < animator.parameterCount; i++)
            {
                parameters.Add(AnimatorControllerData.Parameter(animator.GetParameter(i)));
            }
            return parameters;
        }

        private static JArray Layers(Animator animator)
        {
            var layers = new JArray();
            for (var i = 0; i < animator.layerCount; i++)
            {
                var inTransition = animator.IsInTransition(i);
                var state = inTransition ? animator.GetNextAnimatorStateInfo(i) : animator.GetCurrentAnimatorStateInfo(i);
                layers.Add(new JObject
                {
                    ["index"] = i,
                    ["name"] = animator.GetLayerName(i),
                    ["weight"] = animator.GetLayerWeight(i),
                    ["currentStateHash"] = state.fullPathHash,
                    ["currentStateNormalizedTime"] = state.normalizedTime,
                    ["currentStateLength"] = state.length,
                    ["isInTransition"] = inTransition,
                });
            }
            return layers;
        }

        private static JArray Clips(RuntimeAnimatorController controller)
        {
            var clips = new JArray();
            if (controller == null) return clips;
            foreach (var clip in controller.animationClips)
            {
                clips.Add(new JObject
                {
                    ["name"] = clip.name,
                    ["length"] = clip.length,
                    ["frameRate"] = clip.frameRate,
                    ["isLooping"] = clip.isLooping,
                    ["wrapMode"] = clip.wrapMode.ToString(),
                });
            }
            return clips;
        }

        private static UcliToolResult SetRuntimeParameter(Animator animator, string name, string kind, JToken value)
        {
            Undo.RecordObject(animator, $"Set Animator Parameter {name}");
            switch (kind)
            {
                case "float":
                    var number = value == null ? 0f : ParamReader.RequireFloat(value, "value");
                    animator.SetFloat(name, number);
                    return UcliToolResult.Ok(null, $"Set float '{name}' = {AnimationParams.Num(number)}");
                case "int":
                case "integer":
                    var whole = value == null ? 0 : ParamReader.RequireInt(value, "value");
                    animator.SetInteger(name, whole);
                    return UcliToolResult.Ok(null, $"Set int '{name}' = {whole}");
                case "bool":
                case "boolean":
                    var flag = value != null && ParamReader.RequireBool(value, "value");
                    animator.SetBool(name, flag);
                    return UcliToolResult.Ok(null, $"Set bool '{name}' = {flag}");
                case "trigger":
                    animator.SetTrigger(name);
                    return UcliToolResult.Ok(null, $"Set trigger '{name}'");
                default:
                    return UnknownParameterType(kind);
            }
        }

        private static UcliToolResult SetDefaultParameter(GameObject go, Animator animator, string name, string kind, JToken value)
        {
            var controller = animator.runtimeAnimatorController as AnimatorController;
            if (controller == null)
            {
                return UcliToolResult.Fail($"No AnimatorController assigned to Animator on '{go.name}'. Cannot set parameter defaults in Edit mode.");
            }
            var parameters = controller.parameters;
            var index = System.Array.FindIndex(parameters, candidate => candidate.name == name);
            if (index < 0) return UcliToolResult.Fail($"Parameter '{name}' not found on controller '{controller.name}'.");
            if (kind == "trigger") return UcliToolResult.Ok(null, $"Trigger '{name}' noted (triggers are runtime-only, no default to set)");

            Undo.RecordObject(controller, $"Set Parameter Default {name}");
            string shown;
            switch (kind)
            {
                case "float":
                    var number = value == null ? 0f : ParamReader.RequireFloat(value, "value");
                    parameters[index].defaultFloat = number;
                    shown = $"float '{name}' = {AnimationParams.Num(number)}";
                    break;
                case "int":
                case "integer":
                    var whole = value == null ? 0 : ParamReader.RequireInt(value, "value");
                    parameters[index].defaultInt = whole;
                    shown = $"int '{name}' = {whole}";
                    break;
                case "bool":
                case "boolean":
                    var flag = value != null && ParamReader.RequireBool(value, "value");
                    parameters[index].defaultBool = flag;
                    shown = $"bool '{name}' = {flag}";
                    break;
                default:
                    return UnknownParameterType(kind);
            }
            controller.parameters = parameters;
            AnimationAssets.Save(controller);
            return UcliToolResult.Ok(null, $"Set {shown} (default value, Edit mode)");
        }

        private static UcliToolResult UnknownParameterType(string kind) =>
            UcliToolResult.Fail($"Unknown parameter type: {kind}. Valid: float, int, bool, trigger");
    }
}
