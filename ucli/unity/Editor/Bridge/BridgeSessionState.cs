using UnityEditor;

namespace Ucli.Editor.Bridge
{
    /// <summary>
    /// The bridge's token and port in <see cref="SessionState"/>: they survive a domain reload and are gone when the
    /// Editor restarts, so every Editor session gets a fresh token and a reload keeps the port the client knows.
    /// </summary>
    internal sealed class BridgeSessionState
    {
        public const string DefaultKeyPrefix = "Ucli.Bridge.";
        private const int NoPort = 0;

        private readonly string _tokenKey;
        private readonly string _portKey;

        /// <param name="keyPrefix">SessionState key prefix; tests use their own so the live bridge is untouched.</param>
        public BridgeSessionState(string keyPrefix = DefaultKeyPrefix)
        {
            _tokenKey = keyPrefix + "Token";
            _portKey = keyPrefix + "Port";
        }

        /// <summary>This Editor session's token; created (128-bit, from the crypto RNG) on first use.</summary>
        public string LoadOrCreateToken()
        {
            var token = SessionState.GetString(_tokenKey, "");
            if (!string.IsNullOrEmpty(token)) return token;
            token = AgentToken.New();
            SessionState.SetString(_tokenKey, token);
            return token;
        }

        /// <summary>The port the bridge listened on earlier in this Editor session, if any.</summary>
        public int? LastPort
        {
            get
            {
                var port = SessionState.GetInt(_portKey, NoPort);
                return port == NoPort ? (int?)null : port;
            }
        }

        public void RememberPort(int port) => SessionState.SetInt(_portKey, port);

        /// <summary>Forgets token and port (tests).</summary>
        public void Clear()
        {
            SessionState.EraseString(_tokenKey);
            SessionState.EraseInt(_portKey);
        }
    }
}
