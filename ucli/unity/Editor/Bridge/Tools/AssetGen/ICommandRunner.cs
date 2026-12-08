namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>What a finished helper process gave back.</summary>
    internal sealed class CommandOutput
    {
        public CommandOutput(int exitCode, string stdout)
        {
            ExitCode = exitCode;
            Stdout = stdout;
        }

        public int ExitCode { get; }

        public string Stdout { get; }
    }

    /// <summary>
    /// Runs one fixed OS helper (`/usr/bin/security`, `secret-tool`) and returns its exit code and stdout. A seam so key
    /// lookups are tested without the OS store; stderr is discarded, never surfaced.
    /// </summary>
    internal interface ICommandRunner
    {
        /// <summary>Null when the program could not be started or did not finish in time.</summary>
        CommandOutput Run(string program, string[] arguments);
    }
}
