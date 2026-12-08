using System.Threading;
using System.Threading.Tasks;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// One generation (or library) provider. The key is passed to each call and never kept on the adapter; every
    /// request carrying it goes over https to the provider's own host only (<see cref="GenProviderHttp"/>), and every
    /// error it throws is a <see cref="GenProviderException"/> already scrubbed of it.
    /// </summary>
    internal interface IGenProvider
    {
        string Id { get; }

        /// <summary>Starts the provider task (this is the call that costs money).</summary>
        Task<GenRemoteTask> SubmitAsync(GenRequest request, string key, CancellationToken cancellation);

        Task<GenPollResult> PollAsync(GenRemoteTask task, string key, CancellationToken cancellation);

        /// <summary>
        /// Asks the provider to stop the task. False when the provider has no cancel endpoint (the task then runs, and
        /// bills, to its end) or the call did not go through. Never throws.
        /// </summary>
        Task<bool> CancelAsync(GenRemoteTask task, string key, CancellationToken cancellation);
    }
}
