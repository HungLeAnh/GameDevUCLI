using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Drives one job: submit, poll until the provider is done (every <see cref="PollInterval"/>, at most
    /// <see cref="TimeoutSeconds"/> in all), fetch the result (https only, no key, at most <see cref="MaxDownloadBytes"/>,
    /// redirects followed here one checked hop at a time and only to https), write and import it, then settle the
    /// job. Runs on the Editor's main thread as an async method (continuations come back through Unity's
    /// synchronization context), so it never blocks a tick. The key lives only in this call's frame: it is not on the job,
    /// not in the store, and every error is scrubbed of it before it is recorded.
    ///
    /// A cancel fires the job's token: the step in flight is aborted, the job is settled canceled, and the provider is
    /// asked to cancel too where it has an endpoint (fal); elsewhere the provider task runs on and may still bill.
    /// </summary>
    internal sealed class GenJobRunner
    {
        public const double DefaultTimeoutSeconds = 600.0;
        public const long DefaultMaxDownloadBytes = 512L * 1024 * 1024;
        public const int MaxRedirects = 5;
        public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(3);

        private readonly GenJobStore _store;
        private readonly GenResultWriter _writer;
        private readonly IHttpTransport _http;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;
        private readonly Func<DateTime> _now;

        public GenJobRunner(GenJobStore store, GenResultWriter writer, IHttpTransport http,
            Func<TimeSpan, CancellationToken, Task> delay = null, Func<DateTime> now = null)
        {
            _store = store;
            _writer = writer;
            _http = http;
            _delay = delay ?? ((span, token) => Task.Delay(span, token));
            _now = now ?? (() => DateTime.UtcNow);
        }

        public TimeSpan PollInterval { get; set; } = DefaultPollInterval;

        public double TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

        public long MaxDownloadBytes { get; set; } = DefaultMaxDownloadBytes;

        public async Task RunAsync(GenJob job, IGenProvider provider, GenRequest request, string key)
        {
            var token = _store.TokenFor(job.JobId);
            var secrets = new[] { key };
            var started = _now();
            GenRemoteTask remote = null;
            try
            {
                token.ThrowIfCancellationRequested();
                _store.Update(job, GenJobState.Running, 0f);
                remote = await provider.SubmitAsync(request, key, token);
                if (remote == null) throw new GenProviderException("Provider returned no job id.");
                GenPollResult result;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    if ((_now() - started).TotalSeconds > TimeoutSeconds)
                    {
                        _store.Settle(job, GenJobState.Failed, $"Timed out after {TimeoutSeconds.ToString("0", CultureInfo.InvariantCulture)}s.");
                        await TryCancelRemote(provider, remote, key);
                        return;
                    }
                    result = remote.Ready ?? await provider.PollAsync(remote, key, token);
                    if (result == null) throw new GenProviderException("Provider returned no status.");
                    if (result.State == GenRemoteState.Succeeded) break;
                    if (result.State == GenRemoteState.Failed)
                    {
                        _store.Settle(job, GenJobState.Failed, SecretScrubber.Scrub(result.Error ?? "Provider reported failure.", secrets));
                        return;
                    }
                    _store.Update(job, GenJobState.Running, result.Progress);
                    await _delay(PollInterval, token);
                }
                var bytes = result.InlineData != null && result.InlineData.Length > 0 ? result.InlineData : await DownloadAsync(result.DownloadUrl, token);
                token.ThrowIfCancellationRequested();
                _store.Update(job, GenJobState.Importing, 1f);
                var imported = _writer.Write(request, bytes, result.ResultExt, remote.Metadata);
                if (imported.IsSuccess) _store.Settle(job, GenJobState.Done, null, imported.AssetPath, imported.AssetGuid);
                else _store.Settle(job, GenJobState.Failed, SecretScrubber.Scrub(imported.Error, secrets));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                _store.Settle(job, GenJobState.Canceled, null);
                await TryCancelRemote(provider, remote, key);
            }
            catch (Exception exception)
            {
                _store.Settle(job, GenJobState.Failed, SecretScrubber.Scrub(exception.Message, secrets));
            }
        }

        /// <summary>
        /// The result file: https only, no Authorization header, at most <see cref="MaxDownloadBytes"/>. The transport
        /// follows no redirect: each `Location` is checked (https only) and fetched here, up to <see cref="MaxRedirects"/> hops.
        /// </summary>
        private async Task<byte[]> DownloadAsync(string url, CancellationToken token)
        {
            if (string.IsNullOrEmpty(url)) throw new GenProviderException("Provider succeeded but returned no result data.");
            var refusal = GenUrlPolicy.CheckDownloadUrl(url);
            if (refusal != null) throw new GenProviderException(refusal);
            for (var hop = 0; ; hop++)
            {
                var request = GenHttpRequest.Get(url);
                request.FollowRedirects = false;
                request.MaxResponseBytes = MaxDownloadBytes;
                var response = await _http.SendAsync(request, token);
                var location = response?.RedirectLocation;
                if (location != null)
                {
                    if (hop == MaxRedirects) throw new GenProviderException($"Download failed (more than {MaxRedirects} redirects).");
                    url = NextHop(url, location);
                    continue;
                }
                if (response == null || !response.IsSuccess || response.Body == null || response.Body.Length == 0)
                {
                    var why = response?.TransportError != null ? response.TransportError : "HTTP " + (response?.Status.ToString(CultureInfo.InvariantCulture) ?? "?");
                    throw new GenProviderException($"Download failed ({why}).");
                }
                if (response.Body.LongLength > MaxDownloadBytes)
                    throw new GenProviderException($"Download failed (larger than {SizeText(MaxDownloadBytes)}).");
                return response.Body;
            }
        }

        /// <summary>Where a redirect points (relative to the URL that sent it); https only.</summary>
        private static string NextHop(string from, string location)
        {
            if (!Uri.TryCreate(new Uri(from), location, out var next) || next.Scheme != Uri.UriSchemeHttps)
                throw new GenProviderException("refusing to follow a download redirect to a non-https URL");
            return next.AbsoluteUri;
        }

        /// <summary>"512 MB" for whole megabytes, else "N bytes".</summary>
        public static string SizeText(long bytes) =>
            bytes >= 1024 * 1024 && bytes % (1024 * 1024) == 0
                ? (bytes / (1024 * 1024)).ToString(CultureInfo.InvariantCulture) + " MB"
                : bytes.ToString(CultureInfo.InvariantCulture) + " bytes";

        private static async Task TryCancelRemote(IGenProvider provider, GenRemoteTask remote, string key)
        {
            if (remote == null) return;
            try
            {
                await provider.CancelAsync(remote, key, CancellationToken.None);
            }
            catch (Exception)
            {
                // best effort: the job is already settled
            }
        }
    }
}
