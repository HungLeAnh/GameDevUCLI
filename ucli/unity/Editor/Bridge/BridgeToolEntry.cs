using System.Collections.Generic;

namespace Ucli.Editor.Bridge
{
    /// <summary>One registered wire type: its handler and the param keys it reads.</summary>
    internal sealed class BridgeToolEntry
    {
        public BridgeToolEntry(string wireType, BridgeToolTable.Handler handler, IReadOnlyList<string> paramKeys, bool pending = false, int maxCommands = 0)
        {
            WireType = wireType;
            Handler = handler;
            ParamKeys = paramKeys ?? new string[0];
            Pending = pending;
            MaxCommands = maxCommands;
        }

        public string WireType { get; }

        public BridgeToolTable.Handler Handler { get; }

        public IReadOnlyList<string> ParamKeys { get; }

        /// <summary>True for a handler that starts a job and answers `pending` (the client then polls it).</summary>
        public bool Pending { get; }

        /// <summary>For a handler that runs other commands (`bridge.batch`): how many it takes in one request; 0 for every other.</summary>
        public int MaxCommands { get; }
    }
}
