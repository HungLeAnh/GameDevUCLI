using System;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Meshy's v2 API in one call per model (`Authorization: Bearer <key>`): text `POST /openapi/v2/text-to-3d`, image
    /// `POST /openapi/v2/image-to-3d`, each with `should_texture` (+ `texture_model`) so a textured model is one task and
    /// one bill (MCP's preview + refine is deprecated by Meshy and billed twice). Poll `GET /openapi/v2/tasks/{id}`; the
    /// file comes from `output.model_urls[format]`. Meshy documents no cancel endpoint, so a cancel stops ucli only.
    /// </summary>
    internal sealed class MeshyProvider : IGenProvider
    {
        public const string Host = "api.meshy.ai";
        public const string TextEndpoint = "https://api.meshy.ai/openapi/v2/text-to-3d";
        public const string ImageEndpoint = "https://api.meshy.ai/openapi/v2/image-to-3d";
        public const string TasksEndpoint = "https://api.meshy.ai/openapi/v2/tasks/";
        public const string DefaultModel = "meshy-6";
        public const string DefaultTextureModel = "meshy-7";
        private const string Label = "Meshy";

        private readonly IHttpTransport _http;

        public MeshyProvider(IHttpTransport http)
        {
            _http = http;
        }

        public string Id => "meshy";

        /// <summary>The one-call body: geometry model, texture switch (+ texture model), and the one format wanted.</summary>
        public static JObject Body(GenRequest request)
        {
            var body = new JObject();
            if (request.UsesImage)
                body["image_url"] = !string.IsNullOrEmpty(request.ImageUrl) ? request.ImageUrl : GenLocalImage.ToDataUri(request.ImagePath);
            else
                body["prompt"] = request.Prompt ?? string.Empty;
            body["ai_model"] = string.IsNullOrEmpty(request.Model) ? DefaultModel : request.Model;
            body["should_texture"] = request.Texture;
            if (request.Texture) body["texture_model"] = DefaultTextureModel;
            body["target_formats"] = new JArray(FormatOf(request));
            return body;
        }

        public async Task<GenRemoteTask> SubmitAsync(GenRequest request, string key, CancellationToken cancellation)
        {
            var url = request.UsesImage ? ImageEndpoint : TextEndpoint;
            var response = await GenProviderHttp.SendAsync(_http, GenHttpRequest.PostJson(url, Body(request).ToString(Formatting.None)),
                Host, "Bearer", key, Label + " submit", cancellation);
            var json = GenProviderHttp.ParseOk(response, key, Label, "submit", DetailOf);
            var id = GenProviderHttp.SafeId(json["id"]?.ToString() ?? json["result"]?.ToString());
            if (id == null) throw GenProviderHttp.Fail("Meshy submit returned no task id: " + GenProviderHttp.Detail(response.Text, key), key);
            return new GenRemoteTask { Id = id, StatusUrl = TasksEndpoint + id, Metadata = new JObject { ["format"] = FormatOf(request) } };
        }

        public async Task<GenPollResult> PollAsync(GenRemoteTask task, string key, CancellationToken cancellation)
        {
            var response = await GenProviderHttp.SendAsync(_http, GenHttpRequest.Get(task.StatusUrl), Host, "Bearer", key,
                Label + " poll", cancellation);
            var json = GenProviderHttp.ParseOk(response, key, Label, "poll", DetailOf);
            var progress = GenProviderHttp.Percent(json["progress"]);
            switch ((json["status"]?.ToString() ?? string.Empty).ToUpperInvariant())
            {
                case "SUCCEEDED":
                    var format = task.Metadata?["format"]?.ToString() ?? "glb";
                    var urls = (json["output"] as JObject)?["model_urls"] as JObject ?? json["model_urls"] as JObject;
                    var url = GenProviderHttp.UrlOf(urls?[format]);
                    var extension = format;
                    if (url == null)
                    {
                        url = GenProviderHttp.UrlOf(urls?["glb"]) ?? GenProviderHttp.UrlOf(urls?["fbx"]);
                        extension = url == null ? null : GenProviderHttp.ExtensionOf(url, "glb");
                    }
                    return url == null
                        ? GenPollResult.Failed("Meshy reported success but no model URL was present in the response.")
                        : GenPollResult.Download(url, extension);
                case "FAILED":
                case "EXPIRED":
                    var error = (json["task_error"] as JObject)?["message"]?.ToString() ?? json["message"]?.ToString() ?? "Meshy task failed.";
                    return GenPollResult.Failed(SecretScrubber.Scrub("Meshy task failed: " + GenProviderHttp.Detail(error, key), new[] { key }));
                case "CANCELED":
                case "CANCELLED":
                    return GenPollResult.Failed("Meshy task was canceled on the provider side.");
                case "IN_PROGRESS":
                    return GenPollResult.Pending(GenRemoteState.Running, progress);
                default:
                    return GenPollResult.Pending(GenRemoteState.Queued, progress);
            }
        }

        public Task<bool> CancelAsync(GenRemoteTask task, string key, CancellationToken cancellation) => Task.FromResult(false);

        private static string FormatOf(GenRequest request) =>
            string.IsNullOrEmpty(request.Format) ? "glb" : request.Format.TrimStart('.').ToLowerInvariant();

        private static string DetailOf(JObject json) => json["message"]?.ToString() ?? json["error"]?.ToString();
    }
}
