using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// One HTTP request a provider adapter sends. Headers may hold a key: a request is never logged or echoed. A request
    /// with an `Authorization` header never follows a redirect (<see cref="MayRedirect"/>), so a redirect cannot carry
    /// the key to another host; result downloads follow redirects themselves, one checked hop at a time.
    /// </summary>
    internal sealed class GenHttpRequest
    {
        public const long DefaultMaxResponseBytes = 512L * 1024 * 1024;

        public string Method = "GET";
        public string Url;
        public readonly Dictionary<string, string> Headers = new Dictionary<string, string>();
        public byte[] Body;
        public string ContentType;

        /// <summary>False: a 3xx comes back as the answer instead of being followed.</summary>
        public bool FollowRedirects = true;

        /// <summary>A longer body fails the request with a transport error.</summary>
        public long MaxResponseBytes = DefaultMaxResponseBytes;

        /// <summary>What the transport obeys: never when the request carries a key, whatever <see cref="FollowRedirects"/> says.</summary>
        public bool MayRedirect => FollowRedirects && !Headers.ContainsKey("Authorization");

        public static GenHttpRequest Get(string url) => new GenHttpRequest { Method = "GET", Url = url };

        public static GenHttpRequest PostJson(string url, string json) => new GenHttpRequest
        {
            Method = "POST",
            Url = url,
            Body = Encoding.UTF8.GetBytes(json ?? string.Empty),
            ContentType = "application/json",
        };
    }

    /// <summary>What came back: a status and body, or a transport error (no connection, timeout, aborted).</summary>
    internal sealed class GenHttpResponse
    {
        public int Status;
        public byte[] Body;

        /// <summary>Set when no HTTP answer arrived; null otherwise (a 4xx/5xx is an answer, not a transport error).</summary>
        public string TransportError;

        public readonly Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The `Location` of a 3xx answer, or null.</summary>
        public string RedirectLocation =>
            TransportError == null && Status >= 300 && Status < 400 && Headers.TryGetValue("Location", out var location)
            && !string.IsNullOrEmpty(location)
                ? location
                : null;

        public bool IsSuccess => TransportError == null && Status >= 200 && Status < 300;

        public string Text => Body == null ? string.Empty : Encoding.UTF8.GetString(Body);
    }

    /// <summary>
    /// Sends HTTP for the provider adapters. Production: <see cref="UnityWebRequestTransport"/> (main thread; the task
    /// completes on a later Editor tick, so callers poll it through the pending protocol and never block on it). Tests:
    /// a fake that answers from canned responses, so no test ever reaches a real (paid) endpoint.
    /// </summary>
    internal interface IHttpTransport
    {
        Task<GenHttpResponse> SendAsync(GenHttpRequest request, CancellationToken cancellation);
    }
}
