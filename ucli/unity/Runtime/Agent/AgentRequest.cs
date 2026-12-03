using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ucli
{
    /// <summary>
    /// One `{"type", "params"}` request from the client. The main thread completes it exactly once; the
    /// server thread waits on <see cref="Reply"/>, the framed JSON it sends back (the bridge's reply shape).
    /// </summary>
    internal sealed class AgentRequest
    {
        private readonly TaskCompletionSource<string> _reply = new TaskCompletionSource<string>();

        public AgentRequest(string type, JObject parameters)
        {
            Type = type ?? "";
            Params = parameters ?? new JObject();
        }

        public string Type { get; }

        public JObject Params { get; }

        public Task<string> Reply => _reply.Task;

        /// <summary>True once answered, failed or expired; later answers are ignored.</summary>
        public bool IsDone => _reply.Task.IsCompleted;

        // ---- params ---------------------------------------------------------------------------

        public bool Flag(string name) => Params.Value<bool?>(name) ?? false;

        /// <summary>The param's trimmed text; throws AgentOpException when it is absent or blank.</summary>
        public string Required(string name)
        {
            var value = Params.Value<string>(name);
            if (string.IsNullOrWhiteSpace(value)) throw new AgentOpException($"{name} is required");
            return value.Trim();
        }

        /// <summary>`extra: {name: "UcliPath expr"}` from the project config, in the order sent.</summary>
        public IReadOnlyDictionary<string, string> ExtraFields()
        {
            var fields = new Dictionary<string, string>();
            if (Params["extra"] is JObject extra)
                foreach (var field in extra.Properties()) fields[field.Name] = field.Value.ToString();
            return fields;
        }

        public void Complete(object data, string message = null)
        {
            var result = new JObject { ["success"] = true, ["message"] = message ?? "ok" };
            if (data != null) result["data"] = data as JToken ?? JToken.FromObject(data);
            Answer(new JObject { ["status"] = "success", ["result"] = result });
        }

        /// <summary>The op ran and failed: `success: false` plus the reason, and optional detail data.</summary>
        public void Fail(string error, object data = null)
        {
            var result = new JObject { ["success"] = false, ["error"] = error };
            if (data != null) result["data"] = data as JToken ?? JToken.FromObject(data);
            Answer(new JObject { ["status"] = "success", ["result"] = result });
        }

        public void Expire(int timeoutMs)
        {
            Fail($"timed out after {timeoutMs} ms waiting for the game's main thread (is the Editor paused?)");
        }

        /// <summary>The request could not be read at all (bad JSON, no type).</summary>
        public static string ProtocolError(string error)
        {
            return new JObject { ["status"] = "error", ["error"] = error }.ToString(Formatting.None);
        }

        public static string Pong()
        {
            return new JObject { ["status"] = "success", ["result"] = new JObject { ["message"] = "pong" } }.ToString(Formatting.None);
        }

        private void Answer(JObject reply)
        {
            _reply.TrySetResult(reply.ToString(Formatting.None));
        }
    }
}
