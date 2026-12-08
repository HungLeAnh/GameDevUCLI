using System;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge
{
    /// <summary>
    /// One authenticated `{"type", "params"}` request. The main thread answers it exactly once (later answers are
    /// ignored); the connection's thread waits on <see cref="Reply"/>, the JSON frame it sends back. The main thread
    /// calls <see cref="TryStart"/> before running the handler, so a timeout can tell the client whether it may have run.
    /// </summary>
    internal sealed class BridgeRequest
    {
        /// <summary>The timeout reply once the handler has started; `bridge.py` matches it (keep the two in sync).</summary>
        public const string TimedOutWhileRunningFormat =
            "timed out after {0} ms while the request was running on the Editor's main thread; it may have run";

        private readonly TaskCompletionSource<string> _reply = new TaskCompletionSource<string>();
        private readonly object _gate = new object();
        private bool _started;

        public BridgeRequest(string type, JObject parameters)
        {
            Type = type ?? "";
            Params = parameters ?? new JObject();
        }

        public string Type { get; }

        public JObject Params { get; }

        public Task<string> Reply => _reply.Task;

        /// <summary>True once answered, failed or expired.</summary>
        public bool IsDone => _reply.Task.IsCompleted;

        public void Complete(object data, string message = null) => Answer(BridgeReplies.Success(data, message));

        /// <summary>The tool ran and failed: `success: false` plus the reason, and optional detail data.</summary>
        public void Fail(string error, object data = null) => Answer(BridgeReplies.Failure(error, data));

        /// <summary>The handler threw: a tool failure naming the type and the exception, never the stack.</summary>
        public void FailWithException(Exception exception) =>
            Fail($"{Type} failed: {exception.GetType().Name}: {exception.Message}");

        public void Pending(string jobId, string pollType, double intervalS) =>
            Answer(BridgeReplies.Pending(jobId, pollType, intervalS));

        public void Answer(UcliToolResult result) => Answer(BridgeReplies.From(result));

        /// <summary>
        /// Main thread, just before the handler runs: false when the request was already answered (expired or failed by
        /// a reload), and then it must not run. Serialised with <see cref="Expire"/>, so a timeout knows which it was.
        /// </summary>
        public bool TryStart()
        {
            lock (_gate)
            {
                if (IsDone) return false;
                _started = true;
                return true;
            }
        }

        /// <summary>The client's wait ran out: "never ran" while still queued, "may have run" once the handler started.</summary>
        public void Expire(int timeoutMs)
        {
            lock (_gate)
            {
                if (_started) Fail(string.Format(System.Globalization.CultureInfo.InvariantCulture, TimedOutWhileRunningFormat, timeoutMs));
                else Fail($"timed out after {timeoutMs} ms waiting for the Editor's main thread (is a modal dialog open?)");
            }
        }

        private void Answer(string reply) => _reply.TrySetResult(reply);
    }
}
