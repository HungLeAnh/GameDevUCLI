using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The provider's handle on a submitted task: its id and the URLs the provider gave back for it (fal), or the
    /// outcome itself when the provider answers at once (<see cref="Ready"/>: OpenRouter, Sketchfab). Held in memory by
    /// the job's runner only; it holds no key.
    /// </summary>
    internal sealed class GenRemoteTask
    {
        public string Id;
        public string StatusUrl;
        public string ResultUrl;
        public string CancelUrl;

        /// <summary>Set when the submit already produced the outcome; the runner then does not poll.</summary>
        public GenPollResult Ready;

        /// <summary>Provider data the import needs (Sketchfab: the model's licence and author).</summary>
        public JObject Metadata;
    }
}
