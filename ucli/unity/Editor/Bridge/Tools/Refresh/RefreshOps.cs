using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `refresh` (keys `mode` if_dirty|force, `scope` all|assets|scripts, `compile` none|request): refreshes the asset
    /// database (not for scope `scripts`) and, with `compile: request`, asks for a script compile. It answers right away
    /// with `{refresh_triggered, compile_requested, resulting_state, hint}`; a compile and its domain reload happen after
    /// the answer, and `ucli refresh --wait` waits for them on the client (polling `status`, then reading the console).
    /// Refused while a test run is going (the run would be cut by the reload).
    /// </summary>
    internal static class RefreshOps
    {
        public const string RequestedMessage = "Refresh requested.";
        public const string TestsRunning = "tests_running";
        public const int RetryAfterMs = 5000;

        /// <summary>The hint text MCP for Unity's refresh answered, kept for `--json` parity with the refresh golden.</summary>
        public const string Hint =
            "If Unity enters compilation/domain reload, poll the mcpforunity://editor/state resource until data.advice.ready_for_tools is true.";

        private static readonly string[] Modes = { "if_dirty", "force" };
        private static readonly string[] Scopes = { "all", "assets", "scripts" };
        private static readonly string[] CompileChoices = { "none", "request" };

        public static UcliToolResult Run(JObject parameters) => Run(parameters, UnityRefreshEditor.Instance);

        public static UcliToolResult Run(JObject parameters, IRefreshEditor editor)
        {
            if (!TryChoice(parameters, "mode", Modes, out var mode, out var error)
                || !TryChoice(parameters, "scope", Scopes, out var scope, out error)
                || !TryChoice(parameters, "compile", CompileChoices, out var compile, out error))
                return UcliToolResult.Fail(error);
            if (editor.TestsRunning)
                return UcliToolResult.Fail(TestsRunning, new JObject { ["reason"] = TestsRunning, ["retry_after_ms"] = RetryAfterMs });

            var refreshes = scope != "scripts";
            if (refreshes) editor.Refresh(mode == "force");
            var compiles = compile == "request";
            if (compiles) editor.RequestScriptCompilation();

            return UcliToolResult.Ok(new JObject
            {
                ["refresh_triggered"] = refreshes,
                ["compile_requested"] = compiles,
                ["resulting_state"] = editor.IsCompiling ? "compiling" : editor.IsUpdating ? "asset_import" : "idle",
                ["hint"] = Hint,
            }, RequestedMessage);
        }

        /// <summary>The value of <paramref name="key"/> (its first allowed value when absent), or an error naming the allowed ones.</summary>
        private static bool TryChoice(JObject parameters, string key, string[] allowed, out string value, out string error)
        {
            var token = parameters?[key];
            value = token == null || token.Type == JTokenType.Null ? allowed[0] : token.ToString();
            error = allowed.Contains(value, StringComparer.Ordinal) ? null : $"unknown {key} '{value}' ({string.Join("|", allowed)})";
            return error == null;
        }
    }
}
