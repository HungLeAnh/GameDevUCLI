"""gen: AI asset generation (image, audio, 3D model) and model import (from the Sketchfab library or a local file).
The primary action takes the bare family word (`gen image`); the other actions add their action to it
(`gen image-status`). Generation and import jobs answer `pending`; the runner polls the family's `-status` command.

Every command is served by ucli's own bridge. The provider adapters (fal, OpenRouter, Meshy, Tripo, Sketchfab) run in
the Editor, read the user's key there and never send it over the bridge (docs/plans/ucli-gen-providers.md)."""
from __future__ import annotations

from .dsl import flag, native_spec, opt, pos

_JOB = [pos("job", "job_id", help="job id from a pending request")]
_OUTPUT = [opt("name"), opt("output-folder", "outputFolder", help="folder under Assets/")]
_PROVIDER = [opt("provider"), opt("model")]
_IMAGE_INPUT = [opt("mode", help="text|image"), opt("image-path", "imagePath"), opt("image-url", "imageUrl")]

# Generation: audio, image and 3D model families share the same job commands. Timeouts are the longest a provider job of that kind is polled.
_FAMILIES = (
    ("audio", 600, [opt("duration", type="float", help="seconds")]),
    ("image", 300, [*_IMAGE_INPUT, flag("transparent"), flag("as-sprite", "asSprite"),
                    opt("width", type="int"), opt("height", type="int")]),
    ("model", 300, [*_IMAGE_INPUT, opt("format", help="glb|fbx|obj"), opt("target-size", "targetSize", type="int"),
                    opt("texture", type="bool"), opt("tier")]),
)
for _family, _timeout, _extra in _FAMILIES:
    native_spec("gen", _family, [pos("prompt"), *_PROVIDER, *_extra, *_OUTPUT],
                help="generate; prints the result or a pending job id", default_timeout=_timeout)
    native_spec("gen", f"{_family}-status", _JOB, help="generation job state")
    native_spec("gen", f"{_family}-cancel", _JOB, help="cancel a generation job")
    native_spec("gen", f"{_family}-providers", [], help="available providers")

native_spec("gen", "image-remove-background", [pos("image", "imagePath")],
            help="not implemented in this bridge version (tool answers with error)")

# Model import from the online library (Sketchfab) and from a local file.
native_spec("gen", "import-search", [pos("query"), opt("categories", type="csv"), flag("downloadable"),
                                     opt("count", type="int"), opt("cursor", type="int")],
            help="search the model library")
native_spec("gen", "import-preview", [pos("uid")], help="preview a library model")
native_spec("gen", "import", [pos("uid"), opt("target-size", "targetSize", type="int"), *_OUTPUT],
            help="import a library model (writes ATTRIBUTION.txt next to it); prints the result or a pending job id",
            default_timeout=300)
native_spec("gen", "import-status", _JOB, help="import job state")
native_spec("gen", "import-cancel", _JOB, help="cancel an import job")
native_spec("gen", "import-providers", [], help="available providers")
native_spec("gen", "import-file",
            [pos("source", "sourcePath", help=".fbx|.obj|.glb|.gltf|.zip under Assets/ or an absolute path"),
             *_OUTPUT, opt("target-size", "targetSize", type="int"), opt("animation-type", "animationType")],
            help="import a local model file")
