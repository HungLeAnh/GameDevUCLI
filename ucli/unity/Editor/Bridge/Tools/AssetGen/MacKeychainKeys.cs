namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// A key from the macOS Keychain: the generic password with service `MCPForUnity.AssetGen` and the provider id as
    /// account, read with `/usr/bin/security find-generic-password -w` (prints the password alone).
    /// </summary>
    internal sealed class MacKeychainKeys : IKeySource
    {
        public const string Program = "/usr/bin/security";

        private readonly ICommandRunner _runner;

        public MacKeychainKeys(ICommandRunner runner)
        {
            _runner = runner;
        }

        public static string[] ArgumentsFor(string providerId) =>
            new[] { "find-generic-password", "-s", KeyStore.ServiceName, "-a", providerId, "-w" };

        public bool TryGet(string providerId, out string key) =>
            KeyStore.FromHelperOutput(_runner.Run(Program, ArgumentsFor(providerId)), out key);
    }
}
