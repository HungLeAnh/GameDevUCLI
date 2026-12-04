using Newtonsoft.Json;

namespace Ucli.Editor.Bridge
{
    /// <summary>What the discovery file tells the client: where the bridge listens and the token it must send.</summary>
    internal sealed class BridgeDiscovery
    {
        [JsonProperty("port")] public int Port { get; set; }

        [JsonProperty("pid")] public int Pid { get; set; }

        [JsonProperty("token")] public string Token { get; set; }

        [JsonProperty("reloading")] public bool Reloading { get; set; }

        [JsonProperty("unity_version")] public string UnityVersion { get; set; }

        [JsonProperty("project_path")] public string ProjectPath { get; set; }

        [JsonProperty("started_at")] public string StartedAt { get; set; }

        public BridgeDiscovery AsReloading()
        {
            var copy = (BridgeDiscovery)MemberwiseClone();
            copy.Reloading = true;
            return copy;
        }
    }
}
