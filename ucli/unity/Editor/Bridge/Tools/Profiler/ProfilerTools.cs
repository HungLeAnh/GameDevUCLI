namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `prof.*` wire types. `get-counters` and `memory-take-snapshot` are pending jobs polled on their own wire type.</summary>
    internal static class ProfilerTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.Register("prof.profiler-start", ProfilerSessionOps.Start, "log_file", "enable_callstacks");
            table.Register("prof.profiler-stop", ProfilerSessionOps.Stop);
            table.Register("prof.profiler-status", ProfilerSessionOps.Status);
            table.Register("prof.profiler-set-areas", ProfilerSessionOps.SetAreas, "areas");

            table.Register("prof.get-frame-timing", FrameTimingOps.Get);
            table.RegisterPending(ProfilerCounterOps.WireType, ProfilerCounterOps.Get, "category", "counters", "job_id");
            table.Register("prof.get-object-memory", ObjectMemoryOps.Get, "object_path");

            table.RegisterPending(MemorySnapshotOps.WireType, MemorySnapshotOps.Take, "snapshot_path", "job_id");
            table.Register("prof.memory-list-snapshots", MemorySnapshotOps.List, "search_path");
            table.Register("prof.memory-compare-snapshots", MemorySnapshotOps.Compare, "snapshot_a", "snapshot_b");

            table.Register("prof.frame-debugger-enable", FrameDebuggerOps.Enable);
            table.Register("prof.frame-debugger-disable", FrameDebuggerOps.Disable);
            table.Register("prof.frame-debugger-get-events", FrameDebuggerOps.GetEvents, "page_size", "cursor");
        }
    }
}
