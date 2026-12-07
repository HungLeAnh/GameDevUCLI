using System;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor
{
    /// <summary>
    /// Logic of the wire types `get`, `set`, `dump`, `find` and `invoke` (UcliOwnTools adds the action): get | set | dump | find | invoke over UcliPath, with no compile step.
    /// params: action, expr, value (set), depth (dump), limit (find). The work is UcliReflectOps, shared with the agent.
    /// </summary>
    public static class UcliReflectToolOps
    {
        public static UcliToolResult Run(JObject @params)
        {
            try
            {
                var normalized = UcliToolArgs.Normalize(@params);
                return UcliToolResult.Ok(UcliReflectOps.Run(normalized["action"]?.ToString(), normalized));
            }
            catch (UcliPathException ex) { return UcliToolResult.Fail(ex.Message); }
            catch (Exception ex) { return UcliToolResult.Fail($"{ex.GetType().Name}: {ex.Message}"); }
        }
    }
}
