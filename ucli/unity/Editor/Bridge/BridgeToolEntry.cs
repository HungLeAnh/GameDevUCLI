using System.Collections.Generic;

namespace Ucli.Editor.Bridge
{
    /// <summary>One registered wire type: its handler and the param keys it reads.</summary>
    internal sealed class BridgeToolEntry
    {
        public BridgeToolEntry(string wireType, BridgeToolTable.Handler handler, IReadOnlyList<string> paramKeys, bool pending = false)
        {
            WireType = wireType;
            Handler = handler;
            ParamKeys = paramKeys ?? new string[0];
            Pending = pending;
        }

        public string WireType { get; }

        public BridgeToolTable.Handler Handler { get; }

        public IReadOnlyList<string> ParamKeys { get; }

        /// <summary>True for a handler that starts a job and answers `pending` (the client then polls it).</summary>
        public bool Pending { get; }
    }
}
