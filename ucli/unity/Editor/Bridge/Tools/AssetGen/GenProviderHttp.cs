using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The HTTP rules every provider adapter shares: a key is attached only after the URL passes
    /// <see cref="GenUrlPolicy.CheckCredentialedUrl"/> for the provider's host; a failed answer becomes a
    /// <see cref="GenProviderException"/> naming the provider, the step and the HTTP status (with a hint for 401 / 402 /
    /// 403 / 429), the provider's own detail with the key blanked out and then cut to <see cref="MaxDetail"/> characters
    /// (in that order, so a key straddling the cut cannot leave its start visible). A request carrying the key never
    /// follows a redirect.
    /// </summary>
    internal static class GenProviderHttp
    {
        public const int MaxDetail = 500;

        /// <summary>Sends <paramref name="request"/> with `Authorization: scheme key`, or throws before sending when the URL is not the provider's.</summary>
        public static Task<GenHttpResponse> SendAsync(IHttpTransport http, GenHttpRequest request, string host, string scheme,
            string key, string label, CancellationToken cancellation)
        {
            var refusal = GenUrlPolicy.CheckCredentialedUrl(request.Url, host);
            if (refusal != null) throw new GenProviderException($"{label}: {refusal}");
            request.Headers["Authorization"] = scheme + " " + key;
            request.FollowRedirects = false;
            return http.SendAsync(request, cancellation);
        }

        /// <summary>
        /// The answer's JSON body (an empty object when it has none), or a <see cref="GenProviderException"/> when no
        /// answer came or the status is not 2xx. <paramref name="detailOf"/> picks the provider's error text from the body.
        /// </summary>
        public static JObject ParseOk(GenHttpResponse response, string key, string label, string phase, Func<JObject, string> detailOf)
        {
            if (response == null) throw Fail($"{label} {phase} failed: no answer", key);
            if (response.TransportError != null) throw Fail($"{label} {phase} failed: {response.TransportError}", key);
            var text = response.Text;
            var json = TryParse(text);
            if (!response.IsSuccess)
            {
                string detail = null;
                try
                {
                    detail = json == null ? null : detailOf?.Invoke(json);
                }
                catch (Exception)
                {
                    // an unexpected error shape: fall back to the raw body
                }
                if (string.IsNullOrWhiteSpace(detail)) detail = text;
                throw Fail($"{label} {phase} failed (HTTP {response.Status}): {Detail(detail, key)}{Hint(response.Status)}", key);
            }
            return json ?? new JObject();
        }

        /// <summary>The answer's body as text when it is 2xx, else the same failure as <see cref="ParseOk"/>.</summary>
        public static string TextOk(GenHttpResponse response, string key, string label, string phase, Func<JObject, string> detailOf)
        {
            ParseOk(response, key, label, phase, detailOf);
            return response.Text;
        }

        /// <summary>What a status usually means, for the user: nothing for statuses without a common cause.</summary>
        public static string Hint(int status)
        {
            switch (status)
            {
                case 401: return " (the API key was rejected; check it)";
                case 402: return " (the provider account is out of credits)";
                case 403: return " (the key may not do this, or the account's balance or budget is used up)";
                case 429: return " (rate or concurrency limit reached; wait and retry)";
                default: return string.Empty;
            }
        }

        public static GenProviderException Fail(string message, string key) =>
            new GenProviderException(SecretScrubber.Scrub(message, new[] { key }));

        /// <summary>Provider text for a message: the key blanked out first, then cut to <see cref="MaxDetail"/>.</summary>
        public static string Detail(string text, string key) => Truncate(SecretScrubber.Scrub(text, new[] { key }));

        public static string Truncate(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text.Length <= MaxDetail ? text : text.Substring(0, MaxDetail) + "...";
        }

        public static JObject TryParse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            try
            {
                return JToken.Parse(text) as JObject;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>A string, or the `url` of an object; null for anything else or empty.</summary>
        public static string UrlOf(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return null;
            var url = token.Type == JTokenType.String ? (string)token : (token as JObject)?["url"]?.ToString();
            return string.IsNullOrEmpty(url) ? null : url;
        }

        /// <summary>The extension of a URL's path (lower case, no dot), or <paramref name="fallback"/>.</summary>
        public static string ExtensionOf(string url, string fallback)
        {
            try
            {
                var extension = Path.GetExtension(new Uri(url).AbsolutePath).TrimStart('.').ToLowerInvariant();
                return string.IsNullOrEmpty(extension) ? fallback : extension;
            }
            catch (Exception)
            {
                return fallback;
            }
        }

        /// <summary>A 0-100 progress value as 0..1; 0 when absent or not a number.</summary>
        public static float Percent(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return 0f;
            try
            {
                return Math.Max(0f, Math.Min(1f, token.Value<float>() / 100f));
            }
            catch (Exception)
            {
                return 0f;
            }
        }

        /// <summary>A value to put in a URL path: only letters, digits, `-` and `_` (provider ids), else null.</summary>
        public static string SafeId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 128) return null;
            foreach (var c in id)
            {
                if (!(c < 128 && (char.IsLetterOrDigit(c) || c == '-' || c == '_'))) return null;
            }
            return id;
        }
    }
}
