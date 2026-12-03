"""build: player builds, build settings, scenes and profiles (manage_build). `build run` starts a build and
follows its job the way `test run` follows a test job; the bridge's pending marker is polled by the runner."""
from __future__ import annotations

from .dsl import flag, opt, pos, tool_group

TOOL = "manage_build"
action = tool_group("build", TOOL)
_DEVELOPMENT = flag("development", help="development build")

action("build", [opt("target", help="windows64|android|ios|webgl|..."),
                 opt("subtarget"), opt("output-path", "output_path"),
                 opt("scenes", type="csv"), _DEVELOPMENT,
                 opt("scripting-backend", "scripting_backend"), opt("profile"),
                 opt("options", type="csv", help="build options, e.g. clean_build,auto_run")],
            name="run", help="start a build and follow the job")
action("status", [pos("job", "job_id")], help="build job state")
action("platform", [opt("target"), opt("subtarget")], help="active build platform")
action("settings", [pos("property", help="product_name|company_name|version|bundle_id|..."),
                    opt("target"), opt("value")], help="read or set a build setting")
action("scenes", [opt("scenes", type="csv")], help="scenes in the build settings")
action("profiles", [opt("profile"), flag("activate")], help="build profiles")
action("batch", [opt("targets", type="csv"), opt("profiles", type="csv"),
                 opt("output-dir", "output_dir"), _DEVELOPMENT,
                 opt("options", type="csv")], help="build several targets or profiles")
action("cancel", [pos("job", "job_id")], help="cancel a build job")
