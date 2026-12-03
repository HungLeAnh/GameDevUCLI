using System;

namespace Ucli
{
    /// <summary>An agent op was asked for something it cannot do (a missing or out-of-range parameter, a wrong state). The message names request parameters, not CLI flags.</summary>
    public sealed class AgentOpException : Exception
    {
        public AgentOpException(string message) : base(message) { }
    }
}
