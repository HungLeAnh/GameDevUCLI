using Newtonsoft.Json.Linq;
using UnityEditor.Animations;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The JSON the `anim` replies give for animator parameters, layers, states and transitions.</summary>
    internal static class AnimatorControllerData
    {
        /// <summary>`{name, type, defaultFloat, defaultInt, defaultBool}`.</summary>
        public static JObject Parameter(AnimatorControllerParameter parameter) => new JObject
        {
            ["name"] = parameter.name,
            ["type"] = parameter.type.ToString(),
            ["defaultFloat"] = parameter.defaultFloat,
            ["defaultInt"] = parameter.defaultInt,
            ["defaultBool"] = parameter.defaultBool,
        };

        /// <summary>`{index, name, stateCount, states}` for one layer of a controller.</summary>
        public static JObject Layer(AnimatorControllerLayer layer, int index)
        {
            var machine = layer.stateMachine;
            var states = new JArray();
            foreach (var child in machine.states) states.Add(State(child.state, machine.defaultState == child.state));
            return new JObject
            {
                ["index"] = index,
                ["name"] = layer.name,
                ["stateCount"] = machine.states.Length,
                ["states"] = states,
            };
        }

        private static JObject State(AnimatorState state, bool isDefault)
        {
            var transitions = new JArray();
            foreach (var transition in state.transitions) transitions.Add(Transition(transition));
            return new JObject
            {
                ["name"] = state.name,
                ["speed"] = state.speed,
                ["hasMotion"] = state.motion != null,
                ["motionName"] = AnimationParams.TextOrNull(state.motion != null ? state.motion.name : null),
                ["isDefault"] = isDefault,
                ["transitionCount"] = state.transitions.Length,
                ["transitions"] = transitions,
            };
        }

        private static JObject Transition(AnimatorStateTransition transition)
        {
            var conditions = new JArray();
            foreach (var condition in transition.conditions)
            {
                conditions.Add(new JObject
                {
                    ["parameter"] = condition.parameter,
                    ["mode"] = condition.mode.ToString(),
                    ["threshold"] = condition.threshold,
                });
            }
            return new JObject
            {
                ["destinationState"] = AnimationParams.TextOrNull(transition.destinationState != null ? transition.destinationState.name : null),
                ["hasExitTime"] = transition.hasExitTime,
                ["exitTime"] = transition.exitTime,
                ["duration"] = transition.duration,
                ["conditionCount"] = transition.conditions.Length,
                ["conditions"] = conditions,
            };
        }
    }
}
