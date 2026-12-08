namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// A key from the Linux secret service (libsecret): `secret-tool lookup service MCPForUnity.AssetGen account
    /// <provider>`. No `secret-tool` installed reads as "no key".
    /// </summary>
    internal sealed class LinuxSecretKeys : IKeySource
    {
        public const string Program = "secret-tool";

        private readonly ICommandRunner _runner;

        public LinuxSecretKeys(ICommandRunner runner)
        {
            _runner = runner;
        }

        public static string[] ArgumentsFor(string providerId) =>
            new[] { "lookup", "service", KeyStore.ServiceName, "account", providerId };

        public bool TryGet(string providerId, out string key) =>
            KeyStore.FromHelperOutput(_runner.Run(Program, ArgumentsFor(providerId)), out key);
    }
}
