"""prof: Unity Profiler sessions, frame timing, counters, memory snapshots and the frame debugger. Command words
carry their family (profiler-, memory-, frame-debugger-). `get-counters` and `memory-take-snapshot` answer as
pending jobs (they need Editor frames), polled on their own wire type."""
from __future__ import annotations

from .dsl import flag, native_spec, opt, pos

# Profiler session.
native_spec("prof", "profiler-start", [opt("log-file", "log_file"), flag("callstacks", "enable_callstacks")],
            help="start profiling")
native_spec("prof", "profiler-stop", [], help="stop profiling")
native_spec("prof", "profiler-status", [], help="session state")
native_spec("prof", "profiler-set-areas", [], help="enabled areas; areas=[...] via key=value")

# Frame timing and counters.
native_spec("prof", "get-frame-timing", [], help="frame CPU and GPU times")
native_spec("prof", "get-counters",
            [pos("category", help="Rendering|Memory|Scripts|..."), opt("counters", type="csv", help="counter names")],
            help="counter values for a category")

# Memory.
native_spec("prof", "get-object-memory", [pos("object", "object_path", help="GameObject or asset path")],
            help="memory used by one object")
native_spec("prof", "memory-take-snapshot", [opt("path", "snapshot_path", help=".snap path")],
            help="take a memory snapshot")
native_spec("prof", "memory-list-snapshots", [opt("search-path", "search_path")], help="memory snapshots on disk")
native_spec("prof", "memory-compare-snapshots", [pos("a", "snapshot_a"), pos("b", "snapshot_b")],
            help="difference between two snapshots")

# Frame debugger.
native_spec("prof", "frame-debugger-enable", [], help="enable the frame debugger")
native_spec("prof", "frame-debugger-disable", [], help="disable the frame debugger")
native_spec("prof", "frame-debugger-get-events",
            [opt("page-size", "page_size", type="int"), opt("cursor", type="int")],
            help="draw events of the last frame")
