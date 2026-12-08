"""anim: animators, animator controllers and clips. Spec words are prefixed animator-, controller- and clip-
(`animator-play`); ucli's own bridge serves each as `anim.<spec word>`."""
from __future__ import annotations

from .dsl import native_spec, opt, pos, search_method_opt, target_arg

_TARGET = target_arg("GameObject with an Animator")
_BY = search_method_opt()
_LAYER = opt("layer", "layerIndex", type="int")
_ANIMATOR_LAYER = opt("layer", type="int", help="Animator layer index")
_CONTROLLER = pos("path", "controllerPath", help="Assets/... .controller")
_CLIP = pos("path", "clipPath", help="Assets/... .anim")
_STATE = pos("state", "stateName")

# animator_*: runtime control of a scene Animator.
native_spec("anim", "animator-get-info", [_TARGET, _BY], help="Animator state and parameters")
native_spec("anim", "animator-get-parameter", [_TARGET, _BY, pos("parameter", "parameterName")],
            help="one Animator parameter")
native_spec("anim", "animator-play", [_TARGET, _BY, _STATE, _ANIMATOR_LAYER], help="play a state")
native_spec("anim", "animator-crossfade", [_TARGET, _BY, _STATE, opt("duration", type="float"), _ANIMATOR_LAYER],
            help="crossfade to a state")
native_spec("anim", "animator-set-parameter", [_TARGET, _BY, pos("parameter", "parameterName"),
                                  opt("type", "parameterType")],
            help="set a parameter; value=... via key=value")
native_spec("anim", "animator-set-speed", [_TARGET, _BY, pos("speed", type="float")], help="animator speed")
native_spec("anim", "animator-set-enabled", [_TARGET, _BY, pos("enabled", type="bool")],
            help="enable or disable the Animator")

# controller_*: AnimatorController assets.
native_spec("anim", "controller-create", [_CONTROLLER], help="create an AnimatorController")
native_spec("anim", "controller-get-info", [_CONTROLLER], help="layers, states and parameters")
native_spec("anim", "controller-add-state", [_CONTROLLER, _STATE, _LAYER, opt("clip", "clipPath")],
            help="add a state")
native_spec("anim", "controller-add-transition", [_CONTROLLER, pos("from", "fromState"),
                                     pos("to", "toState"), _LAYER],
            help="add a transition; conditions=[...] via key=value")
native_spec("anim", "controller-add-parameter", [_CONTROLLER, pos("name", "parameterName"),
                                    opt("type", "parameterType"),
                                    opt("default", "defaultValue")],
            help="add a parameter")
native_spec("anim", "controller-assign", [_CONTROLLER, _TARGET, _BY],
            help="assign a controller to a GameObject")
native_spec("anim", "controller-add-layer", [_CONTROLLER, pos("name", "layerName"),
                                opt("weight", type="float"),
                                opt("blending-mode", "blendingMode")],
            help="add a layer")
native_spec("anim", "controller-remove-layer", [_CONTROLLER, opt("index", "layerIndex", type="int"),
                                   opt("name", "layerName")],
            help="remove a layer")
native_spec("anim", "controller-set-layer-weight", [_CONTROLLER, pos("weight", type="float"),
                                       opt("index", "layerIndex", type="int"),
                                       opt("name", "layerName")],
            help="layer weight")
native_spec("anim", "controller-create-blend-tree-1d", [_CONTROLLER, _STATE,
                                           opt("parameter", "blendParameter"), _LAYER],
            help="1D blend tree state")
native_spec("anim", "controller-create-blend-tree-2d", [_CONTROLLER, _STATE,
                                           opt("parameter-x", "blendParameterX"),
                                           opt("parameter-y", "blendParameterY"), _LAYER,
                                           opt("blend-type", "blendType")],
            help="2D blend tree state")
native_spec("anim", "controller-add-blend-tree-child", [_CONTROLLER, _STATE, opt("clip", "clipPath"), _LAYER,
                                           opt("threshold", type="float")],
            help="add a child motion to a blend tree; position=[...] via key=value")

# clip_*: AnimationClip assets.
native_spec("anim", "clip-create", [_CLIP, opt("name"), opt("length", type="float"),
                       opt("frame-rate", "frameRate", type="float"),
                       opt("loop", type="bool")],
            help="create a clip")
native_spec("anim", "clip-get-info", [_CLIP], help="clip length, curves and events")
native_spec("anim", "clip-add-curve", [_CLIP, pos("property", "propertyPath"), opt("type"),
                          opt("relative-path", "relativePath")],
            help="add or replace a float curve; keys=[...] via key=value")
native_spec("anim", "clip-set-curve", [_CLIP, pos("property", "propertyPath"), opt("type"),
                          opt("relative-path", "relativePath")],
            help="set a float curve; keys=[...] via key=value")
native_spec("anim", "clip-set-vector-curve", [_CLIP, pos("property"), opt("type"),
                                 opt("relative-path", "relativePath")],
            help="set a vector curve; keys=[...] via key=value")
native_spec("anim", "clip-create-preset", [_CLIP, pos("preset", help="bounce|rotate|pulse|fade|..."),
                              opt("duration", type="float"), opt("amplitude", type="float"),
                              opt("loop", type="bool"), _TARGET, _BY],
            help="generate a clip from a preset")
native_spec("anim", "clip-assign", [_TARGET, _BY, _CLIP], help="assign a clip to a GameObject")
native_spec("anim", "clip-add-event", [_CLIP, opt("time", type="float"), opt("function", "functionName")],
            help="add an animation event")
native_spec("anim", "clip-remove-event", [_CLIP, opt("index", "eventIndex", type="int"),
                             opt("function", "functionName"), opt("time", type="float")],
            help="remove an animation event")
