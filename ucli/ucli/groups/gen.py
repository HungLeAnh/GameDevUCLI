"""gen: AI asset generation (image, audio, 3D model) and model import (from the Sketchfab library or a local file).
The primary action takes the bare family word (`gen image`); the other actions add their action to it
(`gen image-status`). Generation and import jobs answer `pending`; the runner polls the family's `-status` command.

Commands that need no provider call (listings, status, cancel, remove-background, import-file) are served by ucli's
own bridge. The ones that call a provider (`gen image|audio|model`, `gen import`, `gen import-search|preview`) wait
for the provider adapters (docs/plans/ucli-gen-providers.md) and still name MCP for Unity's tools."""
from __future__ import annotations

from .dsl import action_spec, flag, native_spec, opt, pos

_JOB = [pos("job", "job_id", help="job id from a pending request")]
_OUTPUT = [opt("name"), opt("output-folder", "outputFolder", help="folder under Assets/")]
_PROVIDER = [opt("provider"), opt("model")]
_IMAGE_INPUT = [opt("mode", help="text|image"), opt("image-path", "imagePath"), opt("image-url", "imageUrl")]

# Generation: audio, image and 3D model families share the same job commands.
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
    native_spec("gen", f"{_family}-status", _JOB, help="generation job state")
    native_spec("gen", f"{_family}-cancel", _JOB, help="cancel a generation job")
    native_spec("gen", f"{_family}-providers", [], help="available providers")

native_spec("gen", "image-remove-background", [pos("image", "imagePath")],
            help="not implemented in this bridge version (tool answers with error)")

# Model import from the online library and from a local file.
_IMPORT_TOOL = "import_model"
action_spec("gen", _IMPORT_TOOL, "search", [pos("query"), opt("categories", type="csv"), flag("downloadable"),
                                            opt("count", type="int"), opt("cursor", type="int")],
            name="import-search", help="search the model library")
action_spec("gen", _IMPORT_TOOL, "preview", [pos("uid")], name="import-preview", help="preview a library model")
action_spec("gen", _IMPORT_TOOL, "import", [pos("uid"), opt("target-size", "targetSize", type="int"),
                                            opt("name"), opt("output-folder", "outputFolder")],
            name="import", help="import a library model; prints the result or a pending job id")
native_spec("gen", "import-status", _JOB, help="import job state")
native_spec("gen", "import-cancel", _JOB, help="cancel an import job")
native_spec("gen", "import-providers", [], help="available providers")
native_spec("gen", "import-file",
            [pos("source", "sourcePath", help=".fbx|.obj|.glb|.gltf|.zip under Assets/ or an absolute path"),
             *_OUTPUT, opt("target-size", "targetSize", type="int"), opt("animation-type", "animationType")],
            help="import a local model file")
