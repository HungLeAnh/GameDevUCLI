"""cam: Cinemachine and basic cameras, screenshots. `cam shot` is the short alias of screenshot."""
from __future__ import annotations

from .dsl import flag, native_spec, opt, pos, search_method_opt

_CAMERA = pos("camera", "target", help="camera GameObject name, path or instance id")
_BY = search_method_opt()
_SHOT = [opt("file-name", "fileName", help="screenshot file name"),
         opt("super-size", "superSize", type="int", help="resolution multiplier"),
         flag("include-image", "includeImage", help="return the image data")]

native_spec("cam", "create-camera", [pos("name"), opt("preset", help="follow|look_at|top_down|..."),
                         opt("priority", type="int")],
            help="create a camera")
native_spec("cam", "set-target", [_CAMERA, _BY, opt("follow", help="follow target name"),
                      opt("look-at", "look_at", help="look-at target name")],
            help="set Follow and LookAt targets")
native_spec("cam", "set-lens", [_CAMERA, _BY, opt("fov", "fieldOfView", type="float"),
                    opt("near", "nearClipPlane", type="float"),
                    opt("far", "farClipPlane", type="float"),
                    opt("ortho-size", "orthographicSize", type="float")],
            help="lens settings")
native_spec("cam", "set-priority", [_CAMERA, _BY, pos("priority", type="int")], help="camera priority")
native_spec("cam", "list-cameras", [], help="cameras in the scene")
native_spec("cam", "screenshot", _SHOT, help="capture the Game view")
native_spec("cam", "shot", _SHOT, help="alias of screenshot")
native_spec("cam", "screenshot-multiview", _SHOT, help="capture a surround set of views")
native_spec("cam", "ensure-brain", [], help="add a CinemachineBrain to the main camera")
native_spec("cam", "get-brain-status", [], help="brain state and active camera")
native_spec("cam", "set-body", [_CAMERA, _BY, opt("body-type", "bodyType")], help="Cinemachine body")
native_spec("cam", "set-aim", [_CAMERA, _BY, opt("aim-type", "aimType")], help="Cinemachine aim")
native_spec("cam", "set-noise", [_CAMERA, _BY], help="Cinemachine noise; properties={...} via key=value")
native_spec("cam", "add-extension", [_CAMERA, _BY, pos("extension", "extensionType")],
            help="add a CinemachineExtension")
native_spec("cam", "remove-extension", [_CAMERA, _BY, pos("extension", "extensionType")],
            help="remove a CinemachineExtension")
native_spec("cam", "set-blend", [opt("duration", type="float"), opt("style")],
            help="default blend between cameras")
native_spec("cam", "force-camera", [_CAMERA, _BY], help="force a camera live")
native_spec("cam", "release-override", [], help="release a forced camera")
