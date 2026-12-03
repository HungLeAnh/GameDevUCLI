"""prof: Unity Profiler sessions, frame timing, counters, memory snapshots and the frame debugger
(manage_profiler). Wire actions carry a family prefix (profiler_, memory_, frame_debugger_)."""
from __future__ import annotations

from .dsl import flag, opt, pos, tool_group

TOOL = "manage_profiler"
action = tool_group("prof", TOOL)

# Profiler session.
action("profiler_start", [opt("log-file", "log_file"), flag("callstacks", "enable_callstacks")],
            help="start profiling")
action("profiler_stop", [], help="stop profiling")
action("profiler_status", [], help="session state")
action("profiler_set_areas", [], help="enabled areas; areas=[...] via key=value")

# Frame timing and counters.
action("get_frame_timing", [], help="frame CPU and GPU times")
action("get_counters", [pos("category", help="Rendering|Memory|Scripts|..."),
                        opt("counters", type="csv", help="counter names")],
            help="counter values for a category")

# Memory.
action("get_object_memory", [pos("object", "object_path", help="GameObject or asset path")],
            help="memory used by one object")
action("memory_take_snapshot", [opt("path", "snapshot_path", help=".snap path")],
            help="take a memory snapshot")
action("memory_list_snapshots", [opt("search-path", "search_path")],
            help="memory snapshots on disk")
action("memory_compare_snapshots", [pos("a", "snapshot_a"), pos("b", "snapshot_b")],
            help="difference between two snapshots")

# Frame debugger.
action("frame_debugger_enable", [], help="enable the frame debugger")
action("frame_debugger_disable", [], help="disable the frame debugger")
action("frame_debugger_get_events", [opt("page-size", "page_size", type="int"),
                                     opt("cursor", type="int")],
            help="draw events of the last frame")
