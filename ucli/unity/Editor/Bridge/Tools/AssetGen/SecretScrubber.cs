using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Blanks secrets out of text before it leaves the bridge: every known key value (each key read this session, also
    /// in its JSON-escaped form, `/` as `\/` included, and its URL-encoded form, either hex case), an
    /// auth header value (`Bearer|Key|Token <value>` where the value looks like a credential: 16+ characters with a
    /// digit) and a credential in a URL query (`?key=…`, `&token=…`). Every `gen` reply and error goes through it.
    /// </summary>
    internal static class SecretScrubber
    {
        public const string Mask = "[redacted]";

        /// <summary>Shorter values are not treated as secrets (they would blank ordinary words).</summary>
        public const int MinSecretLength = 4;

        private static readonly Regex AuthValue = new Regex(
            @"\b(Bearer|Key|Token)(\s+)(?=[^\s""',;]*\d)[^\s""',;]{16,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex PercentHex = new Regex("%[0-9A-F]{2}", RegexOptions.CultureInvariant);

        private static readonly Regex QueryCredential = new Regex(
            @"([?&](?:api[_-]?key|key|token|access_token|secret)=)[^&\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string Scrub(string text, IEnumerable<string> secrets)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (secrets != null)
            {
                var ordered = new List<string>();
                foreach (var secret in secrets)
                {
                    if (!string.IsNullOrEmpty(secret) && secret.Length >= MinSecretLength) ordered.Add(secret);
                }
                foreach (var secret in ordered.ToArray()) AddEncodedForms(secret, ordered);
                ordered.Sort((a, b) => b.Length.CompareTo(a.Length)); // a key containing another goes first
                foreach (var secret in ordered) text = text.Replace(secret, Mask);
            }
            text = AuthValue.Replace(text, match => match.Groups[1].Value + match.Groups[2].Value + Mask);
            return QueryCredential.Replace(text, match => match.Groups[1].Value + Mask);
        }

        /// <summary>How a provider may echo <paramref name="secret"/>: JSON-escaped (with or without `\/`) and URL-encoded.</summary>
        private static void AddEncodedForms(string secret, List<string> forms)
        {
            var json = JsonConvert.ToString(secret);
            json = json.Substring(1, json.Length - 2);
            var url = Uri.EscapeDataString(secret);
            var candidates = new[]
            {
                json,
                json.Replace("/", "\\/"),
                url,
                PercentHex.Replace(url, match => match.Value.ToLowerInvariant()),
                url.Replace("%20", "+"),
            };
            foreach (var form in candidates)
            {
                if (form.Length >= MinSecretLength && !forms.Contains(form)) forms.Add(form);
            }
        }

        /// <summary>A copy of the token with every string value (and property name) scrubbed; null stays null.</summary>
        public static JToken Scrub(JToken token, IEnumerable<string> secrets)
        {
            if (token == null) return null;
            var list = secrets == null ? new List<string>() : new List<string>(secrets);
            return ScrubToken(token.DeepClone(), list);
        }

        private static JToken ScrubToken(JToken token, List<string> secrets)
        {
            switch (token.Type)
            {
                case JTokenType.String:
                    return new JValue(Scrub((string)token, secrets));
                case JTokenType.Object:
                    var scrubbed = new JObject();
                    foreach (var property in ((JObject)token).Properties())
                    {
                        scrubbed[Scrub(property.Name, secrets)] = ScrubToken(property.Value, secrets);
                    }
                    return scrubbed;
                case JTokenType.Array:
                    var array = new JArray();
                    foreach (var item in (JArray)token) array.Add(ScrubToken(item, secrets));
                    return array;
                default:
                    return token;
            }
        }

        /// <summary>The result with its message, error and data scrubbed (a pending job keeps its job and poll type).</summary>
        public static UcliToolResult Scrub(UcliToolResult result, IEnumerable<string> secrets)
        {
            if (result == null) return null;
            var list = secrets == null ? new List<string>() : new List<string>(secrets);
            var data = Scrub(result.Data, list);
            if (!result.IsSuccess) return UcliToolResult.Fail(Scrub(result.Error, list), data);
            var job = result.PendingJob;
            return job == null
                ? UcliToolResult.Ok(data, Scrub(result.Message, list))
                : UcliToolResult.Pending(job.JobId, job.PollType, job.IntervalS, data, Scrub(result.Message, list));
        }

        /// <summary>An exception as a tool error, scrubbed (never its stack trace).</summary>
        public static UcliToolResult FromException(Exception exception, IEnumerable<string> secrets) =>
            UcliToolResult.Fail(Scrub(exception?.Message ?? "gen failed", secrets));
    }
}
