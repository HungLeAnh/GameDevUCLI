"""build: player builds, build settings, scenes and profiles. `build run` starts a build and follows its job the
way `test run` follows a test job; the bridge's pending marker is polled by the runner."""
from __future__ import annotations

from .dsl import flag, native_spec, opt, pos

BUILD_TIMEOUT_SECONDS = 1800.0  # a player build is minutes long, whatever the default --timeout is
_DEVELOPMENT = flag("development", help="development build")

native_spec("build", "run", [opt("target", help="windows64|android|ios|webgl|..."),
                             opt("subtarget"), opt("output-path", "output_path"),
                             opt("scenes", type="csv"), _DEVELOPMENT,
                             opt("scripting-backend", "scripting_backend"), opt("profile"),
                             opt("options", type="csv", help="build options, e.g. clean_build,auto_run")],
            help="start a build and follow the job", default_timeout=BUILD_TIMEOUT_SECONDS)
native_spec("build", "status", [pos("job", "job_id")], help="build job state")
native_spec("build", "platform", [opt("target"), opt("subtarget")], help="active build platform")
native_spec("build", "settings", [pos("property", help="product_name|company_name|version|bundle_id|..."),
                                  opt("target"), opt("value")], help="read or set a build setting")
native_spec("build", "scenes", [opt("scenes", type="csv")], help="scenes in the build settings")
native_spec("build", "profiles", [opt("profile"), flag("activate")], help="build profiles")
native_spec("build", "batch", [opt("targets", type="csv"), opt("profiles", type="csv"),
                               opt("output-dir", "output_dir"), _DEVELOPMENT,
                               opt("options", type="csv")], help="build several targets or profiles",
            default_timeout=BUILD_TIMEOUT_SECONDS)
native_spec("build", "cancel", [pos("job", "job_id")], help="cancel a build job (a batch, or a build not started yet)")
