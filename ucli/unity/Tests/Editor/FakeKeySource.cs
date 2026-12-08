using System;
using System.Collections.Generic;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>An in-memory key source (made-up values only): records every lookup, can be told to throw.</summary>
    internal sealed class FakeKeySource : IKeySource
    {
        private readonly Dictionary<string, string> _keys = new Dictionary<string, string>();

        public FakeKeySource(params (string provider, string key)[] keys)
        {
            foreach (var (provider, key) in keys) _keys[provider] = key;
        }

        public List<string> Lookups { get; } = new List<string>();

        public Exception ThrowOnRead { get; set; }

        public bool TryGet(string providerId, out string key)
        {
            Lookups.Add(providerId);
            if (ThrowOnRead != null) throw ThrowOnRead;
            return _keys.TryGetValue(providerId, out key);
        }
    }
}
