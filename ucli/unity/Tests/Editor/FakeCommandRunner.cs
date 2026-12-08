using System.Collections.Generic;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>Stands in for `/usr/bin/security` / `secret-tool`: records each call and answers with a canned output.</summary>
    internal sealed class FakeCommandRunner : ICommandRunner
    {
        private readonly CommandOutput _answer;

        public FakeCommandRunner(CommandOutput answer)
        {
            _answer = answer;
        }

        public List<(string program, string[] arguments)> Calls { get; } = new List<(string, string[])>();

        public CommandOutput Run(string program, string[] arguments)
        {
            Calls.Add((program, arguments));
            return _answer;
        }
    }
}
