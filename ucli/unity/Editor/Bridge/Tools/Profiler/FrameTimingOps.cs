using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`prof get-frame-timing`: the latest FrameTimingManager sample (needs the player setting Frame Timing Stats).</summary>
    internal static class FrameTimingOps
    {
        public static UcliToolResult Get(JObject p)
        {
            if (!FrameTimingManager.IsFeatureEnabled())
            {
                return UcliToolResult.Fail("Frame Timing Stats is not enabled. Enable it in Project Settings > Player > Other Settings > " +
                                           "'Frame Timing Stats', or use a Development Build (always enabled).");
            }
            FrameTimingManager.CaptureFrameTimings();
            var timings = new FrameTiming[1];
            if (FrameTimingManager.GetLatestTimings(1, timings) == 0)
            {
                return UcliToolResult.Ok(new JObject { ["available"] = false }, "No frame timing data available yet (need a few frames).");
            }
            var t = timings[0];
            var data = new JObject
            {
                ["available"] = true,
                ["cpu_frame_time_ms"] = t.cpuFrameTime,
                ["cpu_main_thread_frame_time_ms"] = t.cpuMainThreadFrameTime,
                ["cpu_main_thread_present_wait_time_ms"] = t.cpuMainThreadPresentWaitTime,
                ["cpu_render_thread_frame_time_ms"] = t.cpuRenderThreadFrameTime,
                ["gpu_frame_time_ms"] = t.gpuFrameTime,
                ["frame_start_timestamp"] = t.frameStartTimestamp,
                ["first_submit_timestamp"] = t.firstSubmitTimestamp,
                ["cpu_time_present_called"] = t.cpuTimePresentCalled,
                ["cpu_time_frame_complete"] = t.cpuTimeFrameComplete,
                ["height_scale"] = new JValue(t.heightScale),
                ["width_scale"] = new JValue(t.widthScale),
                ["sync_interval"] = t.syncInterval,
            };
            return UcliToolResult.Ok(data, "Frame timing captured.");
        }
    }
}
