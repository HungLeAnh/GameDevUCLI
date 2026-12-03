using System.Collections.Generic;
using UnityEngine;

namespace Ucli
{
    /// <summary>Warns once per distinct message, so a failure that repeats every frame logs one line, not thousands.</summary>
    internal sealed class LogOnce
    {
        private const int MaxDistinctMessages = 64;

        private readonly HashSet<string> _seen = new HashSet<string>();

        public void Warn(string message)
        {
            if (_seen.Count >= MaxDistinctMessages || !_seen.Add(message)) return;
            Debug.LogWarning(message);
        }
    }
}
