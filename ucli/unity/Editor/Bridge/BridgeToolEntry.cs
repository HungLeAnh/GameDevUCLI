using System.Collections.Generic;

namespace Ucli.Editor.Bridge
{
    /// <summary>One registered wire type: its handler and the param keys it reads.</summary>
    internal sealed class BridgeToolEntry
    {
        public BridgeToolEntry(string wireType, BridgeToolTable.Handler handler, IReadOnlyList<string> paramKeys)
        {
            WireType = wireType;
            Handler = handler;
            ParamKeys = paramKeys ?? new string[0];
        }

        public string WireType { get; }

        public BridgeToolTable.Handler Handler { get; }

        public IReadOnlyList<string> ParamKeys { get; }
    }
}
