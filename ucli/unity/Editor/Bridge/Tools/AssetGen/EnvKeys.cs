using System;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// A key from an environment variable `<prefix><PROVIDER>_API_KEY` (`UCLI_FAL_API_KEY`, `MCPFORUNITY_FAL_API_KEY`).
    /// An empty variable counts as absent.
    /// </summary>
    internal sealed class EnvKeys : IKeySource
    {
        public const string UcliPrefix = "UCLI_";
        public const string McpPrefix = "MCPFORUNITY_";

        private readonly string _prefix;
        private readonly Func<string, string> _getVariable;

        public EnvKeys(string prefix, Func<string, string> getVariable = null)
        {
            _prefix = prefix ?? string.Empty;
            _getVariable = getVariable ?? Environment.GetEnvironmentVariable;
        }

        public string VariableFor(string providerId) => _prefix + (providerId ?? string.Empty).ToUpperInvariant() + "_API_KEY";

        public bool TryGet(string providerId, out string key)
        {
            key = null;
            if (string.IsNullOrEmpty(providerId)) return false;
            var value = _getVariable(VariableFor(providerId));
            if (string.IsNullOrEmpty(value)) return false;
            key = value;
            return true;
        }
    }
}
