"""anim: animators, animator controllers and clips (manage_animation). Wire actions are prefixed
animator_, controller_ and clip_; the spec words keep the prefix (`animator-play`)."""
from __future__ import annotations

from .dsl import opt, pos, search_method_opt, target_arg, tool_group

TOOL = "manage_animation"
action = tool_group("anim", TOOL)
_TARGET = target_arg("GameObject with an Animator")
_BY = search_method_opt()
_LAYER = opt("layer", "layerIndex", type="int")
_ANIMATOR_LAYER = opt("layer", type="int", help="Animator layer index")
_CONTROLLER = pos("path", "controllerPath", help="Assets/... .controller")
_CLIP = pos("path", "clipPath", help="Assets/... .anim")
_STATE = pos("state", "stateName")

# animator_*: runtime control of a scene Animator.
action("animator_get_info", [_TARGET, _BY], help="Animator state and parameters")
action("animator_get_parameter", [_TARGET, _BY, pos("parameter", "parameterName")],
            help="one Animator parameter")
action("animator_play", [_TARGET, _BY, _STATE, _ANIMATOR_LAYER], help="play a state")
action("animator_crossfade", [_TARGET, _BY, _STATE, opt("duration", type="float"), _ANIMATOR_LAYER],
            help="crossfade to a state")
action("animator_set_parameter", [_TARGET, _BY, pos("parameter", "parameterName"),
                                  opt("type", "parameterType")],
            help="set a parameter; value=... via key=value")
action("animator_set_speed", [_TARGET, _BY, pos("speed", type="float")], help="animator speed")
action("animator_set_enabled", [_TARGET, _BY, pos("enabled", type="bool")],
            help="enable or disable the Animator")

# controller_*: AnimatorController assets.
action("controller_create", [_CONTROLLER], help="create an AnimatorController")
action("controller_get_info", [_CONTROLLER], help="layers, states and parameters")
action("controller_add_state", [_CONTROLLER, _STATE, _LAYER, opt("clip", "clipPath")],
            help="add a state")
action("controller_add_transition", [_CONTROLLER, pos("from", "fromState"),
                                     pos("to", "toState"), _LAYER],
            help="add a transition; conditions=[...] via key=value")
action("controller_add_parameter", [_CONTROLLER, pos("name", "parameterName"),
                                    opt("type", "parameterType"),
                                    opt("default", "defaultValue")],
            help="add a parameter")
action("controller_assign", [_CONTROLLER, _TARGET, _BY],
            help="assign a controller to a GameObject")
action("controller_add_layer", [_CONTROLLER, pos("name", "layerName"),
                                opt("weight", type="float"),
                                opt("blending-mode", "blendingMode")],
            help="add a layer")
action("controller_remove_layer", [_CONTROLLER, opt("index", "layerIndex", type="int"),
                                   opt("name", "layerName")],
            help="remove a layer")
action("controller_set_layer_weight", [_CONTROLLER, pos("weight", type="float"),
                                       opt("index", "layerIndex", type="int"),
                                       opt("name", "layerName")],
            help="layer weight")
action("controller_create_blend_tree_1d", [_CONTROLLER, _STATE,
                                           opt("parameter", "blendParameter"), _LAYER],
            help="1D blend tree state")
action("controller_create_blend_tree_2d", [_CONTROLLER, _STATE,
                                           opt("parameter-x", "blendParameterX"),
                                           opt("parameter-y", "blendParameterY"), _LAYER,
                                           opt("blend-type", "blendType")],
            help="2D blend tree state")
action("controller_add_blend_tree_child", [_CONTROLLER, _STATE, opt("clip", "clipPath"), _LAYER,
                                           opt("threshold", type="float")],
            help="add a child motion to a blend tree; position=[...] via key=value")

# clip_*: AnimationClip assets.
action("clip_create", [_CLIP, opt("name"), opt("length", type="float"),
                       opt("frame-rate", "frameRate", type="float"),
                       opt("loop", type="bool")],
            help="create a clip")
action("clip_get_info", [_CLIP], help="clip length, curves and events")
action("clip_add_curve", [_CLIP, pos("property", "propertyPath"), opt("type"),
                          opt("relative-path", "relativePath")],
            help="add or replace a float curve; keys=[...] via key=value")
action("clip_set_curve", [_CLIP, pos("property", "propertyPath"), opt("type"),
                          opt("relative-path", "relativePath")],
            help="set a float curve; keys=[...] via key=value")
action("clip_set_vector_curve", [_CLIP, pos("property"), opt("type"),
                                 opt("relative-path", "relativePath")],
            help="set a vector curve; keys=[...] via key=value")
action("clip_create_preset", [_CLIP, pos("preset", help="bounce|rotate|pulse|fade|..."),
                              opt("duration", type="float"), opt("amplitude", type="float"),
                              opt("loop", type="bool"), _TARGET, _BY],
            help="generate a clip from a preset")
action("clip_assign", [_TARGET, _BY, _CLIP], help="assign a clip to a GameObject")
action("clip_add_event", [_CLIP, opt("time", type="float"), opt("function", "functionName")],
            help="add an animation event")
action("clip_remove_event", [_CLIP, opt("index", "eventIndex", type="int"),
                             opt("function", "functionName"), opt("time", type="float")],
            help="remove an animation event")
