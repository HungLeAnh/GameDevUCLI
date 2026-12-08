using System;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>A provider call that failed. Its message is already scrubbed of the key it was made with.</summary>
    internal sealed class GenProviderException : Exception
    {
        public GenProviderException(string message) : base(message)
        {
        }
    }
}
