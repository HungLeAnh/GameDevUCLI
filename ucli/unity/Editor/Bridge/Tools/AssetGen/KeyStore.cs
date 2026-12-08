using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Reads generation providers' API keys, first match wins (plan decision 17): `UCLI_<PROVIDER>_API_KEY`, then
    /// `MCPFORUNITY_<PROVIDER>_API_KEY`, then the OS store where MCP for Unity's Asset Generation tab saved it (Windows
    /// Credential Manager, macOS Keychain, Linux secret service). Read-only: nothing here writes, lists or deletes a key.
    /// Only ids in <see cref="GenProviders.Ids"/> are looked up.
    ///
    /// Every key this store hands out is remembered in memory (never persisted, never serialised) as
    /// <see cref="SecretsSeen"/>, so <see cref="SecretScrubber"/> can blank it out of any text leaving the bridge.
    /// </summary>
    internal sealed class KeyStore
    {
        public const string ServiceName = "MCPForUnity.AssetGen";

        private static KeyStore _current;

        private readonly IReadOnlyList<IKeySource> _sources;
        private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.Ordinal);
        private readonly object _gate = new object();

        public KeyStore(params IKeySource[] sources)
        {
            _sources = sources ?? new IKeySource[0];
        }

        /// <summary>The Editor's store, built on first use for the running platform.</summary>
        public static KeyStore Current
        {
            get => _current ?? (_current = ForPlatform(Application.platform, null, new ProcessCommandRunner()));
            set => _current = value; // tests put a store of fakes here and null it afterwards
        }

        /// <summary>Env (ucli, then MCP) and the platform's OS store; no OS store on a platform without one.</summary>
        public static KeyStore ForPlatform(RuntimePlatform platform, Func<string, string> getVariable, ICommandRunner runner)
        {
            var sources = new List<IKeySource>
            {
                new EnvKeys(EnvKeys.UcliPrefix, getVariable),
                new EnvKeys(EnvKeys.McpPrefix, getVariable),
            };
            switch (platform)
            {
                case RuntimePlatform.WindowsEditor:
                    sources.Add(new WindowsCredentialKeys());
                    break;
                case RuntimePlatform.OSXEditor:
                    sources.Add(new MacKeychainKeys(runner));
                    break;
                case RuntimePlatform.LinuxEditor:
                    sources.Add(new LinuxSecretKeys(runner));
                    break;
            }
            return new KeyStore(sources.ToArray());
        }

        /// <summary>The sources, in lookup order (for tests of the order).</summary>
        public IReadOnlyList<IKeySource> Sources => _sources;

        public bool TryGet(string providerId, out string key)
        {
            key = null;
            if (!GenProviders.IsKnown(providerId)) return false;
            foreach (var source in _sources)
            {
                string found;
                try
                {
                    if (!source.TryGet(providerId, out found) || string.IsNullOrEmpty(found)) continue;
                }
                catch (Exception)
                {
                    continue; // an unreadable store counts as "no key there"; its error text is never shown
                }
                lock (_gate) _seen.Add(found);
                key = found;
                return true;
            }
            return false;
        }

        /// <summary>True when some source has a key for the provider. The value is not returned.</summary>
        public bool Has(string providerId) => TryGet(providerId, out _);

        /// <summary>Every key handed out so far, for scrubbing.</summary>
        public IReadOnlyCollection<string> SecretsSeen
        {
            get
            {
                lock (_gate) return new List<string>(_seen);
            }
        }

        /// <summary>A helper's stdout as a key: exit 0 and a non-empty first line (trailing newline dropped).</summary>
        internal static bool FromHelperOutput(CommandOutput output, out string key)
        {
            key = null;
            if (output == null || output.ExitCode != 0 || string.IsNullOrEmpty(output.Stdout)) return false;
            var text = output.Stdout.TrimEnd('\r', '\n');
            if (text.Length == 0) return false;
            key = text;
            return true;
        }
    }
}
