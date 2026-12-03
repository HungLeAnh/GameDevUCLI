"""cam: Cinemachine and basic cameras, screenshots (manage_camera). `cam shot` is the short alias of screenshot."""
from __future__ import annotations

from .dsl import bridge_spec, flag, opt, pos, search_method_opt, tool_group

TOOL = "manage_camera"
action = tool_group("cam", TOOL)
_CAMERA = pos("camera", "target", help="camera GameObject name, path or instance id")
_BY = search_method_opt()
_SHOT = [opt("file-name", "fileName", help="screenshot file name"),
         opt("super-size", "superSize", type="int", help="resolution multiplier"),
         flag("include-image", "includeImage", help="return the image data")]

action("create_camera", [pos("name"), opt("preset", help="follow|look_at|top_down|..."),
                         opt("priority", type="int")],
            help="create a camera")
action("set_target", [_CAMERA, _BY, opt("follow", help="follow target name"),
                      opt("look-at", "look_at", help="look-at target name")],
            help="set Follow and LookAt targets")
action("set_lens", [_CAMERA, _BY, opt("fov", "fieldOfView", type="float"),
                    opt("near", "nearClipPlane", type="float"),
                    opt("far", "farClipPlane", type="float"),
                    opt("ortho-size", "orthographicSize", type="float")],
            help="lens settings")
action("set_priority", [_CAMERA, _BY, pos("priority", type="int")], help="camera priority")
action("list_cameras", [], help="cameras in the scene")
action("screenshot", _SHOT, help="capture the Game view")
bridge_spec("cam", "shot", TOOL, "screenshot", _SHOT, help="alias of screenshot")
action("screenshot_multiview", _SHOT, help="capture a surround set of views")
action("ensure_brain", [], help="add a CinemachineBrain to the main camera")
action("get_brain_status", [], help="brain state and active camera")
action("set_body", [_CAMERA, _BY, opt("body-type", "bodyType")], help="Cinemachine body")
action("set_aim", [_CAMERA, _BY, opt("aim-type", "aimType")], help="Cinemachine aim")
action("set_noise", [_CAMERA, _BY], help="Cinemachine noise; properties={...} via key=value")
action("add_extension", [_CAMERA, _BY, pos("extension", "extensionType")],
            help="add a CinemachineExtension")
action("remove_extension", [_CAMERA, _BY, pos("extension", "extensionType")],
            help="remove a CinemachineExtension")
action("set_blend", [opt("duration", type="float"), opt("style")],
            help="default blend between cameras")
action("force_camera", [_CAMERA, _BY], help="force a camera live")
action("release_override", [], help="release a forced camera")
