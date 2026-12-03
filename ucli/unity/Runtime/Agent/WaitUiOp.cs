using System.Collections;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli
{
    /// <summary>
    /// The `wait_ui` op: re-scans every 200 ms (unscaled) until `target` shows unblocked (or, with `gone`, is
    /// no longer showing) and replies `{met, elapsed_ms}`; met=false once `wait_ms` has passed.
    /// </summary>
    internal static class WaitUiOp
    {
        private const int DefaultWaitMs = 10000;
        private const float PollSeconds = 0.2f;

        internal static IEnumerator Start(AgentRequest request, AgentState state)
        {
            var target = request.Required("target");
            return PollUntil(request, state, target, request.Flag("gone"), request.Params.Value<int?>("wait_ms") ?? DefaultWaitMs);
        }

        private static IEnumerator PollUntil(AgentRequest request, AgentState state, string target, bool gone, int waitMs)
        {
            var started = Time.realtimeSinceStartup;
            while (!request.IsDone)
            {
                var scan = state.LastScan = UiScanner.Scan(new UiScanOptions());
                var isShowing = scan.Match(target).Any(e => e.BlockedBy == null);
                var elapsedMs = (int)((Time.realtimeSinceStartup - started) * 1000);
                if (isShowing != gone || elapsedMs >= waitMs)
                {
                    request.Complete(new JObject { ["met"] = isShowing != gone, ["elapsed_ms"] = elapsedMs });
                    yield break;
                }
                yield return new WaitForSecondsRealtime(PollSeconds);
            }
        }
    }
}
