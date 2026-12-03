using System;

namespace Ucli
{
    /// <summary>A UcliPath expression that could not be parsed, resolved, converted or applied. The message is meant for the agent.</summary>
    public sealed class UcliPathException : Exception
    {
        public UcliPathException(string message) : base(message) { }
    }
}
