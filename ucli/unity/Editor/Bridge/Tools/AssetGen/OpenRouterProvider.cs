using System;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// OpenRouter images through chat completions, as MCP calls it (`POST openrouter.ai/api/v1/chat/completions`,
    /// `Authorization: Bearer <key>`, `modalities: ["image","text"]`). The call is synchronous: the submit carries the
    /// whole generation and its answer holds the image (a base64 data URL, or a link), so the task is
    /// <see cref="GenRemoteTask.Ready"/> and never polled. There is no cancel endpoint; a cancel aborts the HTTP request.
    /// </summary>
    internal sealed class OpenRouterProvider : IGenProvider
    {
        public const string Host = "openrouter.ai";
        public const string Endpoint = "https://openrouter.ai/api/v1/chat/completions";
        public const string DefaultModel = "google/gemini-2.5-flash-image";
        public const string NoImageError = "OpenRouter returned no image. The selected model may not support image output.";
        private const string Label = "OpenRouter";

        private readonly IHttpTransport _http;

        public OpenRouterProvider(IHttpTransport http)
        {
            _http = http;
        }

        public string Id => "openrouter";

        public async Task<GenRemoteTask> SubmitAsync(GenRequest request, string key, CancellationToken cancellation)
        {
            var model = string.IsNullOrEmpty(request.Model) ? DefaultModel : request.Model;
            JToken content = request.Prompt ?? string.Empty;
            if (request.UsesImage)
            {
                var reference = !string.IsNullOrEmpty(request.ImageUrl) ? request.ImageUrl : GenLocalImage.ToDataUri(request.ImagePath);
                content = new JArray(
                    new JObject { ["type"] = "text", ["text"] = request.Prompt ?? string.Empty },
                    new JObject { ["type"] = "image_url", ["image_url"] = new JObject { ["url"] = reference } });
            }
            var userTurn = new JObject { ["role"] = "user", ["content"] = content };
            var body = new JObject
            {
                ["model"] = model,
                ["messages"] = new JArray { userTurn },
                ["modalities"] = new JArray { "image", "text" }, // an image back, with any text the model adds
            };
            var response = await GenProviderHttp.SendAsync(_http, GenHttpRequest.PostJson(Endpoint, body.ToString(Formatting.None)),
                Host, "Bearer", key, Label + " request", cancellation);
            var json = GenProviderHttp.ParseOk(response, key, Label, "request", DetailOf);
            return new GenRemoteTask { Id = "ready", Ready = Outcome(ImageUrl(json)) };
        }

        public Task<GenPollResult> PollAsync(GenRemoteTask task, string key, CancellationToken cancellation) =>
            Task.FromResult(task?.Ready ?? GenPollResult.Failed(NoImageError));

        public Task<bool> CancelAsync(GenRemoteTask task, string key, CancellationToken cancellation) => Task.FromResult(false);

        private static GenPollResult Outcome(string url)
        {
            if (string.IsNullOrEmpty(url)) return GenPollResult.Failed(NoImageError);
            if (!url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return GenPollResult.Download(url, GenProviderHttp.ExtensionOf(url, "png"));
            var marker = url.IndexOf("base64,", StringComparison.OrdinalIgnoreCase);
            if (marker < 0) return GenPollResult.Failed("OpenRouter returned an unrecognized image payload.");
            try
            {
                var bytes = Convert.FromBase64String(url.Substring(marker + "base64,".Length));
                return GenPollResult.Inline(bytes, ExtensionOfMime(url.Substring(5, Math.Max(0, marker - 5)).TrimEnd(';')));
            }
            catch (FormatException)
            {
                return GenPollResult.Failed("OpenRouter image was not valid base64.");
            }
        }

        private static string ExtensionOfMime(string mime)
        {
            switch ((mime ?? string.Empty).ToLowerInvariant())
            {
                case "image/jpeg":
                case "image/jpg": return "jpg";
                case "image/webp": return "webp";
                case "image/gif": return "gif";
                default: return "png";
            }
        }

        private static string ImageUrl(JObject json)
        {
            var choices = json["choices"] as JArray;
            var message = choices != null && choices.Count > 0 ? (choices[0] as JObject)?["message"] as JObject : null;
            if (message == null) return null;
            if (message["images"] is JArray images && images.Count > 0)
            {
                var url = GenProviderHttp.UrlOf((images[0] as JObject)?["image_url"]) ?? GenProviderHttp.UrlOf(images[0]);
                if (url != null) return url;
            }
            if (message["content"] is JArray parts)
            {
                foreach (var part in parts)
                {
                    var url = GenProviderHttp.UrlOf((part as JObject)?["image_url"]);
                    if (url != null) return url;
                }
            }
            return null;
        }

        private static string DetailOf(JObject json)
        {
            var error = json["error"];
            if (error == null || error.Type == JTokenType.Null) return null;
            return error.Type == JTokenType.Object ? error["message"]?.ToString() : error.ToString();
        }
    }
}
