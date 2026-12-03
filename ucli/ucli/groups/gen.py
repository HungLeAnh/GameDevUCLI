"""gen: AI asset generation (generate_audio, generate_image, generate_model) and model import
(import_model, import_model_file). The primary action takes the bare family word (`gen image`); the other
actions add their action to it (`gen image-status`). Generation jobs are polled by the runner."""
from __future__ import annotations

from .dsl import action_spec, bridge_spec, flag, opt, pos

_JOB = [pos("job", "job_id", help="job id from a pending request")]
_OUTPUT = [opt("name"), opt("output-folder", "outputFolder", help="folder under Assets/")]
_PROVIDER = [opt("provider"), opt("model")]
_IMAGE_INPUT = [opt("mode", help="text|image"), opt("image-path", "imagePath"), opt("image-url", "imageUrl")]

# Generation: audio, image and 3D model families share the same job actions.
_FAMILIES = (
    ("audio", "generate_audio", [opt("duration", type="float", help="seconds")]),
    ("image", "generate_image", [*_IMAGE_INPUT, flag("transparent"), flag("as-sprite", "asSprite"),
                                 opt("width", type="int"), opt("height", type="int")]),
    ("model", "generate_model", [*_IMAGE_INPUT, opt("format"), opt("target-size", "targetSize", type="int"),
                                 opt("texture", type="bool"), opt("tier")]),
)
for _family, _tool, _extra in _FAMILIES:
    action_spec("gen", _tool, "generate", [pos("prompt"), *_PROVIDER, *_extra, *_OUTPUT],
                name=_family, help="generate; prints the result or a pending job id")
    action_spec("gen", _tool, "status", _JOB, name=f"{_family}-status", help="generation job state")
    action_spec("gen", _tool, "cancel", _JOB, name=f"{_family}-cancel", help="cancel a generation job")
    action_spec("gen", _tool, "list_providers", [], name=f"{_family}-providers", help="available providers")

action_spec("gen", "generate_image", "remove_background", [pos("image", "imagePath")],
            name="image-remove-background", help="not implemented in this bridge version (tool answers with error)")

# Model import from the online library (import_model) and from a local file (import_model_file).
_IMPORT_TOOL = "import_model"
action_spec("gen", _IMPORT_TOOL, "search", [pos("query"), opt("categories", type="csv"), flag("downloadable"),
                                            opt("count", type="int"), opt("cursor", type="int")],
            name="import-search", help="search the model library")
action_spec("gen", _IMPORT_TOOL, "preview", [pos("uid")], name="import-preview", help="preview a library model")
action_spec("gen", _IMPORT_TOOL, "import", [pos("uid"), opt("target-size", "targetSize", type="int"),
                                            opt("name"), opt("output-folder", "outputFolder")],
            name="import", help="import a library model; prints the result or a pending job id")
action_spec("gen", _IMPORT_TOOL, "status", _JOB, name="import-status", help="import job state")
action_spec("gen", _IMPORT_TOOL, "cancel", _JOB, name="import-cancel", help="cancel an import job")
action_spec("gen", _IMPORT_TOOL, "list_providers", [], name="import-providers", help="available providers")
bridge_spec("gen", "import-file", "import_model_file", None,
            [pos("source", "sourcePath", help=".fbx|.obj|.glb|.gltf|.zip under Assets/ or an absolute path"),
             *_OUTPUT, opt("target-size", "targetSize", type="int"), opt("animation-type", "animationType")],
            help="import a local model file")
