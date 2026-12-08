namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `anim.*` wire types: scene animators, animator controller assets and animation clip assets.</summary>
    internal static class AnimationTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.Register("anim.animator-get-info", AnimatorOps.GetInfo, "target", "searchMethod");
            table.Register("anim.animator-get-parameter", AnimatorOps.GetParameter, "target", "searchMethod", "parameterName");
            table.Register("anim.animator-play", AnimatorOps.Play, "target", "searchMethod", "stateName", "layer");
            table.Register("anim.animator-crossfade", AnimatorOps.Crossfade, "target", "searchMethod", "stateName", "duration", "layer");
            table.Register("anim.animator-set-parameter", AnimatorOps.SetParameter, "target", "searchMethod", "parameterName", "parameterType", "value");
            table.Register("anim.animator-set-speed", AnimatorOps.SetSpeed, "target", "searchMethod", "speed");
            table.Register("anim.animator-set-enabled", AnimatorOps.SetEnabled, "target", "searchMethod", "enabled");

            table.Register("anim.controller-create", ControllerOps.Create, "controllerPath");
            table.Register("anim.controller-get-info", ControllerOps.GetInfo, "controllerPath");
            table.Register("anim.controller-add-state", ControllerOps.AddState, "controllerPath", "stateName", "layerIndex", "clipPath", "speed", "isDefault");
            table.Register("anim.controller-add-transition", ControllerOps.AddTransition,
                "controllerPath", "fromState", "toState", "layerIndex", "hasExitTime", "duration", "exitTime", "conditions");
            table.Register("anim.controller-add-parameter", ControllerOps.AddParameter, "controllerPath", "parameterName", "parameterType", "defaultValue");
            table.Register("anim.controller-assign", ControllerOps.Assign, "controllerPath", "target", "searchMethod");
            table.Register("anim.controller-add-layer", ControllerOps.AddLayer, "controllerPath", "layerName", "weight", "blendingMode");
            table.Register("anim.controller-remove-layer", ControllerOps.RemoveLayer, "controllerPath", "layerIndex", "layerName");
            table.Register("anim.controller-set-layer-weight", ControllerOps.SetLayerWeight, "controllerPath", "weight", "layerIndex", "layerName");
            table.Register("anim.controller-create-blend-tree-1d", ControllerOps.CreateBlendTree1D, "controllerPath", "stateName", "blendParameter", "layerIndex");
            table.Register("anim.controller-create-blend-tree-2d", ControllerOps.CreateBlendTree2D,
                "controllerPath", "stateName", "blendParameterX", "blendParameterY", "layerIndex", "blendType");
            table.Register("anim.controller-add-blend-tree-child", ControllerOps.AddBlendTreeChild,
                "controllerPath", "stateName", "clipPath", "layerIndex", "threshold", "position");

            table.Register("anim.clip-create", ClipOps.Create, "clipPath", "name", "length", "frameRate", "loop");
            table.Register("anim.clip-get-info", ClipOps.GetInfo, "clipPath");
            table.Register("anim.clip-add-curve", ClipOps.AddCurve, "clipPath", "propertyPath", "type", "relativePath", "keys");
            table.Register("anim.clip-set-curve", ClipOps.SetCurve, "clipPath", "propertyPath", "type", "relativePath", "keys");
            table.Register("anim.clip-set-vector-curve", ClipOps.SetVectorCurve, "clipPath", "property", "propertyPath", "type", "relativePath", "keys");
            table.Register("anim.clip-create-preset", ClipPresets.Create,
                "clipPath", "preset", "duration", "amplitude", "loop", "target", "searchMethod", "offset");
            table.Register("anim.clip-assign", ClipOps.Assign, "target", "searchMethod", "clipPath");
            table.Register("anim.clip-add-event", ClipOps.AddEvent,
                "clipPath", "time", "functionName", "stringParameter", "floatParameter", "intParameter");
            table.Register("anim.clip-remove-event", ClipOps.RemoveEvent, "clipPath", "eventIndex", "functionName", "time");
        }
    }
}
