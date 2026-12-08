using System;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>A pb command cannot go on; the message is the tool error the client prints.</summary>
    internal sealed class ProBuilderError : Exception
    {
        public ProBuilderError(string message, Exception inner = null) : base(message, inner)
        {
        }
    }
}
