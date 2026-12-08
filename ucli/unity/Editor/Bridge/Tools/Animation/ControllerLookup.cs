using Newtonsoft.Json.Linq;
using UnityEditor.Animations;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Finding the layer, state machine and state a controller command names.</summary>
    internal static class ControllerLookup
    {
        /// <summary>The controller asset at `controllerPath`.</summary>
        public static bool TryController(JObject p, out AnimatorController controller, out string path, out UcliToolResult failure) =>
            AnimationAssets.TryLoad(p, "controllerPath", "AnimatorController", out controller, out path, out failure);

        /// <summary>`layerIndex` (default 0), checked against the controller's layers.</summary>
        public static bool TryLayerIndex(AnimatorController controller, JObject p, out int layerIndex, out UcliToolResult failure)
        {
            failure = null;
            layerIndex = ParamReader.IntOf(p, "layerIndex") ?? 0;
            var count = controller.layers.Length;
            if (layerIndex >= 0 && layerIndex < count) return true;
            failure = UcliToolResult.Fail($"Layer index {layerIndex} out of range (0-{count - 1})");
            return false;
        }

        /// <summary>The state with this name directly in the layer's root state machine; null when there is none.</summary>
        public static AnimatorState FindState(AnimatorStateMachine machine, string name)
        {
            foreach (var child in machine.states)
            {
                if (child.state.name == name) return child.state;
            }
            return null;
        }

        /// <summary>The layer named by `layerIndex` or `layerName`; the index wins when both are given.</summary>
        public static bool TryLayerByIndexOrName(AnimatorController controller, JObject p, out int layerIndex, out string layerName, out UcliToolResult failure)
        {
            failure = null;
            var layers = controller.layers;
            var givenIndex = ParamReader.IntOf(p, "layerIndex");
            layerName = ParamReader.TextOf(p, "layerName");
            layerIndex = -1;
            if (!givenIndex.HasValue && string.IsNullOrEmpty(layerName))
            {
                failure = UcliToolResult.Fail("Either 'layerIndex' or 'layerName' is required");
                return false;
            }
            if (givenIndex.HasValue)
            {
                layerIndex = givenIndex.Value;
                if (layerIndex < 0 || layerIndex >= layers.Length)
                {
                    failure = UcliToolResult.Fail($"Layer index {layerIndex} out of range (0-{layers.Length - 1})");
                    return false;
                }
                layerName = layers[layerIndex].name;
                return true;
            }
            var wanted = layerName;
            layerIndex = System.Array.FindIndex(layers, layer => layer.name == wanted);
            if (layerIndex >= 0) return true;
            failure = UcliToolResult.Fail($"Layer '{layerName}' not found");
            return false;
        }
    }
}
