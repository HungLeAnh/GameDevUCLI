using System;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `exec` (keys `code`, `safety_checks`): runs a C# snippet in the Editor and answers what it returned. Unless safety
    /// checks are explicitly off, <see cref="ExecSafety"/> refuses blocked patterns before anything compiles. Replies:
    /// `{result, compiler}` (no `result` when the snippet returned null); `Compilation failed` + `{errors, compiler}`;
    /// `Runtime error: msg` + `{exceptionType, stackTrace, compiler}`.
    /// </summary>
    internal static class ExecOps
    {
        public const string ExecutedMessage = "Code executed successfully.";
        public const string MissingCode = "Required parameter 'code' is missing or empty.";
        public const string CompilationFailed = "Compilation failed";

        public static UcliToolResult Run(JObject parameters) =>
            Run(parameters?["code"]?.ToString(), SafetyChecks(parameters?["safety_checks"]));

        public static UcliToolResult Run(string code, bool safetyChecks)
        {
            if (string.IsNullOrWhiteSpace(code)) return UcliToolResult.Fail(MissingCode);
            if (safetyChecks)
            {
                var blocked = ExecSafety.FindBlockedPattern(code);
                if (blocked != null) return UcliToolResult.Fail(ExecSafety.Refusal(blocked));
            }
            var compilation = ExecCompiler.Shared.Compile(code);
            if (!compilation.Succeeded)
            {
                return UcliToolResult.Fail(CompilationFailed,
                    new JObject { ["errors"] = JArray.FromObject(compilation.Errors), ["compiler"] = ExecCompiler.CompilerName });
            }
            return Invoke(compilation.Assembly);
        }

        /// <summary>Safety checks stay on unless the caller sent an explicit false (a value that is not a boolean keeps them on).</summary>
        private static bool SafetyChecks(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return true;
            if (token.Type == JTokenType.Boolean) return (bool)token;
            return !(bool.TryParse(token.ToString(), out var value) && !value);
        }

        private static UcliToolResult Invoke(Assembly assembly)
        {
            var entry = assembly.GetType(ExecCompiler.ClassName)?.GetMethod(ExecCompiler.MethodName, BindingFlags.Public | BindingFlags.Static);
            if (entry == null) return UcliToolResult.Fail("exec could not find the compiled snippet's entry point");
            object value;
            try
            {
                value = entry.Invoke(null, null);
            }
            catch (TargetInvocationException ex)
            {
                return RuntimeError(ex.InnerException ?? ex);
            }
            catch (Exception ex)
            {
                return RuntimeError(ex);
            }
            var data = new JObject();
            if (value != null) data["result"] = ToJson(value);
            data["compiler"] = ExecCompiler.CompilerName;
            return UcliToolResult.Ok(data, ExecutedMessage);
        }

        private static UcliToolResult RuntimeError(Exception error) =>
            UcliToolResult.Fail($"Runtime error: {error.Message}", new JObject
            {
                ["exceptionType"] = error.GetType().Name,
                ["stackTrace"] = error.StackTrace,
                ["compiler"] = ExecCompiler.CompilerName,
            });

        /// <summary>Numbers, strings and booleans as they are; anything else as JSON, or its ToString() when it has no JSON form.</summary>
        private static JToken ToJson(object value)
        {
            if (value is JToken token) return token;
            if (value.GetType().IsPrimitive || value is string || value is decimal) return new JValue(value);
            try
            {
                return JToken.FromObject(value);
            }
            catch (Exception)
            {
                return new JValue(value.ToString());
            }
        }
    }
}
