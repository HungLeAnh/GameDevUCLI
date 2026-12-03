using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor
{
    /// <summary>
    /// What a ucli tool's logic returns, free of any bridge type: success (message + optional data) or an error.
    /// The MCP adapter (UcliMcpTools) maps it to the bridge's reply.
    /// </summary>
    public sealed class UcliToolResult
    {
        private UcliToolResult(bool isSuccess, string message, JToken data, string error)
        {
            IsSuccess = isSuccess;
            Message = message;
            Data = data;
            Error = error;
        }

        public bool IsSuccess { get; }

        public string Message { get; }

        public JToken Data { get; }

        public string Error { get; }

        public static UcliToolResult Ok(JToken data = null, string message = "ok") => new UcliToolResult(true, message, data, null);

        public static UcliToolResult Fail(string error) => new UcliToolResult(false, null, null, error);

        /// <summary>The `{total, items:[line]}` payload shared by the list-returning tools; only the first `limit` lines are shown.</summary>
        public static UcliToolResult Items(IReadOnlyList<string> lines, int limit)
        {
            var shown = new JArray();
            for (var i = 0; i < lines.Count && i < limit; i++) shown.Add(lines[i]);
            return Ok(new JObject { ["total"] = lines.Count, ["items"] = shown });
        }
    }
}
