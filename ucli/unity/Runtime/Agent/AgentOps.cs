using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli
{
    /// <summary>
    /// Routes a request's type to its handler, on the main thread. An immediate op answers inside its call; a
    /// deferred op (click settle, wait_ui polling, shot) returns a coroutine that answers later. Errors fail the
    /// request. The client's liveness check is the literal `ping` frame, answered by the server: it is not an op.
    /// </summary>
    internal static class AgentOps
    {
        private static readonly AgentOpTable Default = new AgentOpTable()
            .Immediate("ui", Ui)
            .Immediate("here", Here)
            .Immediate("rec_start", RecStart)
            .Immediate("rec_stop", RecStop)
            .Immediate("get", Reflect)
            .Immediate("set", Reflect)
            .Immediate("dump", Reflect)
            .Immediate("invoke", Reflect)
            .Immediate("find", Reflect)
            .Deferred("click", ClickOp.Start)
            .Deferred("wait_ui", WaitUiOp.Start)
            .Deferred("shot", ShotOp.Start);

        /// <summary>The coroutine that will answer the request later, or null when it is already answered or failed.</summary>
        public static IEnumerator Handle(AgentRequest request, AgentState state) => Dispatch(Default, request, state);

        internal static IEnumerator Dispatch(AgentOpTable table, AgentRequest request, AgentState state)
        {
            if (!table.TryGet(request.Type, out var op))
            {
                request.Fail($"unknown op '{request.Type}' ({string.Join("|", table.Types)})");
                return null;
            }
            try
            {
                return op(request, state);
            }
            catch (Exception ex) when (ex is AgentOpException || ex is UcliPathException)
            {
                request.Fail(ex.Message);
            }
            catch (Exception ex)
            {
                request.Fail(Describe(ex));
            }
            return null;
        }

        public static string Describe(Exception ex)
        {
            var cause = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            return $"{cause.GetType().Name}: {cause.Message}";
        }

        private static void Ui(AgentRequest request, AgentState state)
        {
            var options = new UiScanOptions
            {
                All = request.Flag("all"),
                TextOnly = request.Flag("text"),
                Under = request.Params.Value<string>("under"),
            };
            var scan = state.LastScan = UiScanner.Scan(options);
            request.Complete(new JObject { ["text"] = scan.Render(), ["count"] = scan.Elements.Count });
        }

        private static void Here(AgentRequest request, AgentState state)
        {
            request.Complete(HereReport.DataFor(request));
        }

        private static void Reflect(AgentRequest request, AgentState state)
        {
            var expr = request.Params.Value<string>("expr") ?? "";
            if (expr.TrimStart().StartsWith("A:", StringComparison.Ordinal))
                throw new UcliPathException("A: is Editor only: assets are not reachable through the agent");
            request.Complete(UcliReflectOps.Run(request.Type, request.Params));
        }

        private static void RecStart(AgentRequest request, AgentState state)
        {
            if (!TapRecorder.IsInputSupported)
                throw new AgentOpException("rec is unsupported: this build does not use the legacy Input class (ENABLE_LEGACY_INPUT_MANAGER)");
            if (state.Recorder.IsRecording) throw new AgentOpException("already recording (rec_stop first)");
            state.Recorder.Start(Time.realtimeSinceStartup);
            request.Complete(null, "recording");
        }

        private static void RecStop(AgentRequest request, AgentState state)
        {
            if (!state.Recorder.IsRecording) throw new AgentOpException("not recording (rec_start first)");
            var script = state.Recorder.Stop();
            request.Complete(new JObject { ["script"] = script, ["lines"] = script.Split('\n').Count(l => l.Length > 0) });
        }
    }
}
