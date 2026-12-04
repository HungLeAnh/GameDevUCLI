using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge
{
    /// <summary>
    /// Wire type -> handler. The transport reaches handlers only through this table. Filled once at load, on the main
    /// thread, before the server starts; read afterwards from connection threads too (lookups only).
    /// </summary>
    internal sealed class BridgeToolTable
    {
        public delegate UcliToolResult Handler(JObject parameters);

        private readonly Dictionary<string, BridgeToolEntry> _entries = new Dictionary<string, BridgeToolEntry>();

        /// <param name="paramKeys">The param keys the handler reads (the contract manifest).</param>
        public void Register(string wireType, Handler handler, params string[] paramKeys)
        {
            if (string.IsNullOrEmpty(wireType)) throw new ArgumentException("a wire type is required", nameof(wireType));
            if (_entries.ContainsKey(wireType)) throw new ArgumentException($"wire type '{wireType}' is registered twice", nameof(wireType));
            _entries[wireType] = new BridgeToolEntry(wireType, handler ?? throw new ArgumentNullException(nameof(handler)), paramKeys);
        }

        public bool TryGet(string wireType, out BridgeToolEntry entry) => _entries.TryGetValue(wireType ?? "", out entry);

        public IEnumerable<BridgeToolEntry> Entries => _entries.Values;
    }
}
