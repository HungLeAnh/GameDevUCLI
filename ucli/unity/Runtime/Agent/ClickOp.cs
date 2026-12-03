using System.Collections;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli
{
    /// <summary>
    /// The `click` op: resolves the target against a scan, refuses a non-interactable or blocked element (unless
    /// `force`), clicks it, waits `settle_ms` (unscaled) and replies with the here-report. A target that matches
    /// nothing or several elements fails the request.
    /// </summary>
    internal static class ClickOp
    {
        private const int DefaultSettleMs = 300;
        private const int MaxCandidates = 5;

        internal static IEnumerator Start(AgentRequest request, AgentState state)
        {
            var element = ResolveTarget(request, state);
            if (element == null) return null;
            if (!request.Flag("force") && Refusal(element) is string refusal)
            {
                request.Fail(refusal);
                return null;
            }
            if (!UiClicker.Click(element, out var error))
            {
                request.Fail(error);
                return null;
            }
            return SettleThenReport(request, request.Params.Value<int?>("settle_ms") ?? DefaultSettleMs);
        }

        /// <summary>`#n` comes from the last scan; anything else scans now. Fails the request and returns null unless exactly one clickable matches.</summary>
        private static UiElement ResolveTarget(AgentRequest request, AgentState state)
        {
            var target = request.Required("target");
            var scan = target.StartsWith("#") ? state.LastScan : (state.LastScan = UiScanner.Scan(new UiScanOptions()));
            if (scan == null) throw new AgentOpException($"no scan to resolve {target} against: run `ui` first");
            var matches = scan.Match(target, e => e.Kind == UiElement.Clickable);
            if (matches.Count == 1) return matches[0];
            if (matches.Count == 0) request.Fail($"no UI element matches '{target}'");
            else request.Fail($"ambiguous '{target}': {matches.Count} matches", new JArray(matches.Take(MaxCandidates).Select(scan.RenderLine)));
            return null;
        }

        private static string Refusal(UiElement element)
        {
            if (!element.Interactable) return $"{element.Name} is not interactable (pass force to click anyway)";
            if (element.BlockedBy != null) return $"{element.Name} is blocked by {element.BlockedBy} (pass force to click anyway)";
            return null;
        }

        private static IEnumerator SettleThenReport(AgentRequest request, int settleMs)
        {
            if (settleMs > 0) yield return new WaitForSecondsRealtime(settleMs / 1000f);
            request.Complete(HereReport.DataFor(request));
        }
    }
}
