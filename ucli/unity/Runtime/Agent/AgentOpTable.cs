using System;
using System.Collections;
using System.Collections.Generic;

namespace Ucli
{
    /// <summary>
    /// The registry of ops by request type. An immediate op answers inside its call; a deferred op returns a
    /// coroutine that answers later. Both are stored in one shape, wrapped once here, so a caller never has to
    /// know which kind it runs: the coroutine is null for an immediate op.
    /// </summary>
    internal sealed class AgentOpTable
    {
        internal delegate IEnumerator Op(AgentRequest request, AgentState state);

        private readonly Dictionary<string, Op> _ops = new Dictionary<string, Op>();

        public IEnumerable<string> Types => _ops.Keys;

        public AgentOpTable Immediate(string type, Action<AgentRequest, AgentState> op)
        {
            _ops[type] = (request, state) =>
            {
                op(request, state);
                return null;
            };
            return this;
        }

        public AgentOpTable Deferred(string type, Func<AgentRequest, AgentState, IEnumerator> op)
        {
            _ops[type] = new Op(op);
            return this;
        }

        public bool TryGet(string type, out Op op) => _ops.TryGetValue(type, out op);
    }
}
