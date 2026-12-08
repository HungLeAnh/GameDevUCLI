using System;
using System.Diagnostics;
using System.Text;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Runs a helper with no shell, its output redirected, and a time limit (a keychain prompt must not hang the bridge).
    /// Arguments are quoted one by one; callers pass only fixed words and known provider ids.
    /// </summary>
    internal sealed class ProcessCommandRunner : ICommandRunner
    {
        private readonly int _timeoutMs;

        public ProcessCommandRunner(int timeoutMs = 5000)
        {
            _timeoutMs = timeoutMs;
        }

        public CommandOutput Run(string program, string[] arguments)
        {
            var info = new ProcessStartInfo(program, Join(arguments))
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            try
            {
                using (var process = Process.Start(info))
                {
                    if (process == null) return null;
                    process.StandardInput.Close();
                    var stdout = process.StandardOutput.ReadToEndAsync();
                    process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(_timeoutMs))
                    {
                        try { process.Kill(); } catch (Exception) { /* already gone */ }
                        return null;
                    }
                    return stdout.Wait(_timeoutMs) ? new CommandOutput(process.ExitCode, stdout.Result) : null;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static string Join(string[] arguments)
        {
            var builder = new StringBuilder();
            foreach (var argument in arguments ?? new string[0])
            {
                if (builder.Length > 0) builder.Append(' ');
                builder.Append('"').Append((argument ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"');
            }
            return builder.ToString();
        }
    }
}
