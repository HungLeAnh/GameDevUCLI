using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// fal.ai's queue API, for images and audio (`Authorization: Key <key>`). Submit `POST queue.fal.run/<model>` (image
    /// mode: `<model>/edit` with `image_urls`), poll the returned `status_url`, read the result from `response_url`, and
    /// cancel with `PUT cancel_url`. Every URL the queue hands back is re-checked against `queue.fal.run` before the key
    /// goes with it. Result files (CDN links) are fetched by the runner without the key.
    /// </summary>
    internal sealed class FalProvider : IGenProvider
    {
        public const string Host = "queue.fal.run";
        public const string QueueBase = "https://queue.fal.run/";
        public const string DefaultImageModel = "fal-ai/flux-2";
        public const string DefaultAudioModel = "fal-ai/stable-audio-25/text-to-audio";
        private const string Label = "fal";

        /// <summary>A fal model id: `owner/app` plus optional sub-paths, URL-safe characters only.</summary>
        private static readonly Regex ModelId = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._-]*(/[A-Za-z0-9][A-Za-z0-9._-]*)+$", RegexOptions.CultureInvariant);

        /// <summary>Audio models with a duration knob: request key, default, min and max seconds (MCP's catalog).</summary>
        private static readonly Dictionary<string, (string field, float fallback, float min, float max)> AudioDurations =
            new Dictionary<string, (string, float, float, float)>(StringComparer.OrdinalIgnoreCase)
            {
                [DefaultAudioModel] = ("seconds_total", 30f, 1f, 190f),
                ["cassetteai/sound-effects-generator"] = ("duration", 10f, 1f, 30f),
                ["cassetteai/music-generator"] = ("duration", 10f, 1f, 180f),
            };

        private readonly IHttpTransport _http;
        private readonly string _family;

        public FalProvider(IHttpTransport http, string family)
        {
            _http = http;
            _family = family;
        }

        public string Id => "fal";

        public static bool IsValidModelId(string model) => model != null && ModelId.IsMatch(model) && !model.Contains("..");

        /// <summary>The request body MCP sends: `prompt` and the model's duration field (clamped, whole seconds) when it has one.</summary>
        public static JObject AudioBody(string model, string prompt, float duration)
        {
            var body = new JObject { ["prompt"] = prompt ?? string.Empty };
            if (AudioDurations.TryGetValue(model, out var rule))
            {
                var seconds = duration > 0f ? duration : rule.fallback;
                seconds = Math.Min(Math.Max(seconds, Math.Max(1f, rule.min)), rule.max);
                body[rule.field] = Math.Max(1, (int)Math.Floor(seconds));
            }
            return body;
        }

        public async Task<GenRemoteTask> SubmitAsync(GenRequest request, string key, CancellationToken cancellation)
        {
            var audio = _family == GenProviders.Audio;
            var model = string.IsNullOrEmpty(request.Model) ? (audio ? DefaultAudioModel : DefaultImageModel) : request.Model;
            if (!IsValidModelId(model)) throw new GenProviderException($"Invalid fal model id '{model}'.");
            JObject body;
            string url;
            if (audio)
            {
                url = QueueBase + model;
                body = AudioBody(model, request.Prompt, request.Duration);
            }
            else
            {
                body = new JObject { ["prompt"] = request.Prompt ?? string.Empty, ["num_images"] = 1 };
                if (request.UsesImage)
                {
                    url = QueueBase + model + "/edit";
                    var reference = !string.IsNullOrEmpty(request.ImageUrl) ? request.ImageUrl : GenLocalImage.ToDataUri(request.ImagePath);
                    body["image_urls"] = new JArray(reference);
                }
                else
                {
                    url = QueueBase + model;
                    if (request.Width > 0 && request.Height > 0)
                        body["image_size"] = new JObject { ["width"] = request.Width, ["height"] = request.Height };
                }
            }
            var response = await GenProviderHttp.SendAsync(_http, GenHttpRequest.PostJson(url, body.ToString(Formatting.None)),
                Host, "Key", key, Label + " submit", cancellation);
            var json = GenProviderHttp.ParseOk(response, key, Label, "submit", DetailOf);
            var requestId = GenProviderHttp.SafeId(json["request_id"]?.ToString());
            var responseUrl = json["response_url"]?.ToString();
            if (requestId == null && string.IsNullOrEmpty(responseUrl))
                throw GenProviderHttp.Fail("fal submit returned no request_id: " + GenProviderHttp.Detail(response.Text, key), key);
            // Queue URLs name owner/app only (no sub-path), so a fallback is built from the model's first two segments.
            var requests = QueueBase + OwnerApp(model) + "/requests/" + requestId;
            if (string.IsNullOrEmpty(responseUrl)) responseUrl = requests;
            return new GenRemoteTask
            {
                Id = requestId,
                ResultUrl = responseUrl,
                StatusUrl = json["status_url"]?.ToString() ?? responseUrl + "/status",
                CancelUrl = json["cancel_url"]?.ToString() ?? responseUrl + "/cancel",
            };
        }

        public async Task<GenPollResult> PollAsync(GenRemoteTask task, string key, CancellationToken cancellation)
        {
            var statusResponse = await GenProviderHttp.SendAsync(_http, GenHttpRequest.Get(task.StatusUrl), Host, "Key", key,
                Label + " status", cancellation);
            var status = GenProviderHttp.ParseOk(statusResponse, key, Label, "status", DetailOf);
            var state = (status["status"]?.ToString() ?? string.Empty).ToUpperInvariant();
            switch (state)
            {
                case "IN_QUEUE":
                    return GenPollResult.Pending(GenRemoteState.Queued, 0f);
                case "IN_PROGRESS":
                    return GenPollResult.Pending(GenRemoteState.Running, 0f);
                case "COMPLETED":
                case "OK":
                    var error = ErrorOf(status);
                    if (error != null) return GenPollResult.Failed(SecretScrubber.Scrub("fal task failed: " + GenProviderHttp.Detail(error, key), new[] { key }));
                    break;
                case "ERROR":
                case "FAILED":
                    return GenPollResult.Failed(SecretScrubber.Scrub(GenProviderHttp.Detail(ErrorOf(status) ?? "fal task failed.", key), new[] { key }));
                default:
                    return GenPollResult.Failed(SecretScrubber.Scrub($"fal returned an unexpected status '{GenProviderHttp.Detail(state, key)}'.", new[] { key }));
            }
            var resultResponse = await GenProviderHttp.SendAsync(_http, GenHttpRequest.Get(task.ResultUrl), Host, "Key", key,
                Label + " result", cancellation);
            var result = GenProviderHttp.ParseOk(resultResponse, key, Label, "result", DetailOf);
            var audio = _family == GenProviders.Audio;
            var url = audio ? AudioUrl(result) : ImageUrl(result);
            if (string.IsNullOrEmpty(url))
                return GenPollResult.Failed(audio ? "fal completed but no audio URL was present in the result."
                    : "fal completed but no image URL was present in the result.");
            return GenPollResult.Download(url, GenProviderHttp.ExtensionOf(url, audio ? "wav" : "png"));
        }

        public async Task<bool> CancelAsync(GenRemoteTask task, string key, CancellationToken cancellation)
        {
            if (task?.CancelUrl == null) return false;
            try
            {
                var request = new GenHttpRequest { Method = "PUT", Url = task.CancelUrl };
                var response = await GenProviderHttp.SendAsync(_http, request, Host, "Key", key, Label + " cancel", cancellation);
                return response != null && response.IsSuccess; // 200 OK / 202 CANCELLATION_REQUESTED; 400 = already done
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string OwnerApp(string model)
        {
            var parts = model.Split('/');
            return parts[0] + "/" + parts[1];
        }

        private static string ErrorOf(JObject status)
        {
            var error = status["error"];
            if (error == null || error.Type == JTokenType.Null) return null;
            var text = error.Type == JTokenType.String ? (string)error : error.ToString(Formatting.None);
            return string.IsNullOrWhiteSpace(text) ? null : text; // callers blank the key, then cut
        }

        private static string DetailOf(JObject json)
        {
            var detail = json["detail"] ?? json["error"];
            if (detail == null || detail.Type == JTokenType.Null) return null;
            return detail.Type == JTokenType.String ? (string)detail : detail.ToString(Formatting.None);
        }

        private static string ImageUrl(JObject result)
        {
            if (result["images"] is JArray images && images.Count > 0)
            {
                var url = GenProviderHttp.UrlOf(images[0]);
                if (url != null) return url;
            }
            return GenProviderHttp.UrlOf(result["image"]);
        }

        private static string AudioUrl(JObject result) =>
            GenProviderHttp.UrlOf(result["audio"]) ?? GenProviderHttp.UrlOf(result["audio_file"]) ?? GenProviderHttp.UrlOf(result["audio_url"]);
    }
}
