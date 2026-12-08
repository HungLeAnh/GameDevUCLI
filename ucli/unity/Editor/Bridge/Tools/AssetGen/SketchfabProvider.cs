using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Sketchfab's Data API v3 with the user's API token (`Authorization: Token <token>`): search `GET /v3/search`,
    /// preview `GET /v3/models/{uid}`, and the import job's submit: the model's details (kept for its licence and author)
    /// then `GET /v3/models/{uid}/download` for the glTF archive's short-lived link, fetched by the runner without the
    /// token. Nothing to poll and nothing to cancel remotely.
    /// </summary>
    internal sealed class SketchfabProvider : IGenProvider
    {
        public const string Host = "api.sketchfab.com";
        public const string SearchEndpoint = "https://api.sketchfab.com/v3/search";
        public const string ModelsEndpoint = "https://api.sketchfab.com/v3/models/";
        public const string AttributionFile = "ATTRIBUTION.txt";
        private const string Label = "Sketchfab";

        private readonly IHttpTransport _http;

        public SketchfabProvider(IHttpTransport http)
        {
            _http = http;
        }

        public string Id => "sketchfab";

        /// <summary>A Sketchfab uid is letters and digits only; anything else could steer the request path.</summary>
        public static bool IsValidUid(string uid) => GenProviderHttp.SafeId(uid) != null && uid.IndexOf('-') < 0 && uid.IndexOf('_') < 0;

        /// <summary>The search query string: models only, then the optional filters that were given.</summary>
        public static string SearchUrl(string query, string categories, bool downloadable, int? count, string cursor)
        {
            var pairs = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("type", "models"),
                new KeyValuePair<string, string>("downloadable", downloadable ? "true" : "false"),
                new KeyValuePair<string, string>("q", query ?? string.Empty),
            };
            if (!string.IsNullOrEmpty(categories)) pairs.Add(new KeyValuePair<string, string>("categories", categories));
            if (count != null) pairs.Add(new KeyValuePair<string, string>("count", count.Value.ToString(CultureInfo.InvariantCulture)));
            if (!string.IsNullOrEmpty(cursor)) pairs.Add(new KeyValuePair<string, string>("cursor", cursor));
            return SearchEndpoint + "?" + string.Join("&", pairs.Select(pair => pair.Key + "=" + Uri.EscapeDataString(pair.Value)));
        }

        /// <summary>The raw search answer (results and cursors), as MCP returns it.</summary>
        public async Task<string> SearchAsync(string query, string categories, bool downloadable, int? count, string cursor, string key,
            CancellationToken cancellation)
        {
            var response = await GenProviderHttp.SendAsync(_http, GenHttpRequest.Get(SearchUrl(query, categories, downloadable, count, cursor)),
                Host, "Token", key, Label + " search", cancellation);
            return GenProviderHttp.TextOk(response, key, Label, "search", DetailOf);
        }

        /// <summary>The raw model details.</summary>
        public async Task<string> PreviewAsync(string uid, string key, CancellationToken cancellation)
        {
            if (!IsValidUid(uid)) throw new GenProviderException($"Invalid Sketchfab uid '{GenProviderHttp.Truncate(uid)}'.");
            var response = await GenProviderHttp.SendAsync(_http, GenHttpRequest.Get(ModelsEndpoint + uid), Host, "Token", key,
                Label + " preview", cancellation);
            return GenProviderHttp.TextOk(response, key, Label, "preview", DetailOf);
        }

        public async Task<GenRemoteTask> SubmitAsync(GenRequest request, string key, CancellationToken cancellation)
        {
            var uid = request.Uid;
            var details = GenProviderHttp.TryParse(await PreviewAsync(uid, key, cancellation)) ?? new JObject();
            var response = await GenProviderHttp.SendAsync(_http, GenHttpRequest.Get(ModelsEndpoint + uid + "/download"), Host, "Token", key,
                Label + " download", cancellation);
            var json = GenProviderHttp.ParseOk(response, key, Label, "download", DetailOf);
            var url = GenProviderHttp.UrlOf(json["gltf"]);
            if (url == null)
                throw GenProviderHttp.Fail($"Sketchfab download returned no gltf url for '{uid}': {GenProviderHttp.Detail(response.Text, key)}", key);
            return new GenRemoteTask { Id = uid, Ready = GenPollResult.Download(url, "zip"), Metadata = details };
        }

        public Task<GenPollResult> PollAsync(GenRemoteTask task, string key, CancellationToken cancellation) =>
            Task.FromResult(task?.Ready ?? GenPollResult.Failed("Sketchfab returned no download."));

        public Task<bool> CancelAsync(GenRemoteTask task, string key, CancellationToken cancellation) => Task.FromResult(false);

        /// <summary>
        /// The licence + author note written next to an imported model (Sketchfab's download guidelines ask for the
        /// licence and the author to be shown with the model). Fields missing from the details read "unknown".
        /// </summary>
        public static string Attribution(string uid, JObject details, DateTime downloadedUtc)
        {
            var user = details?["user"] as JObject;
            var license = details?["license"] as JObject;
            var author = Text(user?["displayName"]) ?? Text(user?["username"]);
            var username = Text(user?["username"]);
            var builder = new StringBuilder();
            builder.Append("Title: ").Append(Text(details?["name"]) ?? "unknown").Append('\n');
            builder.Append("Author: ").Append(author ?? "unknown");
            if (username != null && username != author) builder.Append(" (").Append(username).Append(')');
            builder.Append('\n');
            builder.Append("Author profile: ").Append(Text(user?["profileUrl"]) ?? "unknown").Append('\n');
            builder.Append("Licence: ").Append(Text(license?["label"]) ?? Text(details?["license"]) ?? "unknown").Append('\n');
            builder.Append("Licence URL: ").Append(Text(license?["url"]) ?? "unknown").Append('\n');
            builder.Append("Source: ").Append(Text(details?["viewerUrl"]) ?? "https://sketchfab.com/3d-models/" + uid).Append('\n');
            builder.Append("Sketchfab uid: ").Append(uid).Append('\n');
            builder.Append("Downloaded (UTC): ").Append(downloadedUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('\n');
            return builder.ToString();
        }

        private static string Text(JToken token)
        {
            if (token == null || token.Type != JTokenType.String) return null;
            var text = ((string)token).Replace('\r', ' ').Replace('\n', ' ').Trim();
            return text.Length == 0 ? null : GenProviderHttp.Truncate(text);
        }

        private static string DetailOf(JObject json)
        {
            var detail = json["detail"] ?? json["error"];
            return detail == null || detail.Type == JTokenType.Null ? null : detail.ToString();
        }
    }
}
