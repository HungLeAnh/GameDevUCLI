using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Tripo's v3 API (international base `https://openapi.tripo3d.ai/v3`, `Authorization: Bearer <key>`). Text
    /// `POST /generation/text-to-model`, image `POST /generation/image-to-model` with `input` = a hosted URL or the
    /// `file_token` of a local image uploaded first (`POST /files`, multipart `file`). Poll `GET /tasks/{id}`; the file
    /// is `output.model_url` (a .glb). Every answer is `{code, data}` and `code` must be 0. Tripo documents no cancel
    /// endpoint, so a cancel stops ucli only.
    /// </summary>
    internal sealed class TripoProvider : IGenProvider
    {
        public const string Host = "openapi.tripo3d.ai";
        public const string Base = "https://openapi.tripo3d.ai/v3";
        public const string DefaultModel = "v3.1-20260211";
        private const string Label = "Tripo";

        private readonly IHttpTransport _http;

        public TripoProvider(IHttpTransport http)
        {
            _http = http;
        }

        public string Id => "tripo";

        public async Task<GenRemoteTask> SubmitAsync(GenRequest request, string key, CancellationToken cancellation)
        {
            var model = string.IsNullOrEmpty(request.Model) ? DefaultModel : request.Model;
            JObject body;
            string url;
            if (request.UsesImage)
            {
                var input = !string.IsNullOrEmpty(request.ImageUrl) ? request.ImageUrl : await UploadAsync(request.ImagePath, key, cancellation);
                url = Base + "/generation/image-to-model";
                body = new JObject { ["input"] = input };
            }
            else
            {
                url = Base + "/generation/text-to-model";
                body = new JObject { ["prompt"] = request.Prompt ?? string.Empty };
            }
            body["model"] = model;
            body["texture"] = request.Texture;
            body["pbr"] = request.Texture;
            var response = await GenProviderHttp.SendAsync(_http, GenHttpRequest.PostJson(url, body.ToString(Formatting.None)),
                Host, "Bearer", key, Label + " submit", cancellation);
            var json = ParseOk(response, key, "submit");
            var taskId = GenProviderHttp.SafeId((json["data"] as JObject)?["task_id"]?.ToString());
            if (taskId == null) throw GenProviderHttp.Fail("Tripo submit returned no task_id: " + GenProviderHttp.Detail(response.Text, key), key);
            return new GenRemoteTask { Id = taskId, StatusUrl = Base + "/tasks/" + taskId };
        }

        public async Task<GenPollResult> PollAsync(GenRemoteTask task, string key, CancellationToken cancellation)
        {
            var response = await GenProviderHttp.SendAsync(_http, GenHttpRequest.Get(task.StatusUrl), Host, "Bearer", key,
                Label + " poll", cancellation);
            var data = ParseOk(response, key, "poll")["data"] as JObject ?? new JObject();
            var progress = GenProviderHttp.Percent(data["progress"]);
            switch ((data["status"]?.ToString() ?? string.Empty).ToLowerInvariant())
            {
                case "queued":
                    return GenPollResult.Pending(GenRemoteState.Queued, progress);
                case "running":
                    return GenPollResult.Pending(GenRemoteState.Running, progress);
                case "success":
                    if (data["files_expired"]?.Type == JTokenType.Boolean && (bool)data["files_expired"])
                        return GenPollResult.Failed("Tripo's result files have expired.");
                    var output = data["output"] as JObject;
                    var url = GenProviderHttp.UrlOf(output?["model_url"]) ?? GenProviderHttp.UrlOf(output?["pbr_model"])
                              ?? GenProviderHttp.UrlOf(output?["model"]);
                    return url == null
                        ? GenPollResult.Failed("Tripo reported success but no model URL was present in the response.")
                        : GenPollResult.Download(url, GenProviderHttp.ExtensionOf(url, "glb"));
                case "cancelled":
                case "canceled":
                    return GenPollResult.Failed("Tripo task was canceled on the provider side.");
                default:
                    // failed, and any status v3 does not document: fail rather than poll to the timeout
                    var error = data["error_message"]?.ToString() ?? data["error"]?.ToString() ?? "Tripo task failed.";
                    var code = data["error_code"]?.ToString();
                    var text = "Tripo task failed: " + GenProviderHttp.Detail(error, key) + (string.IsNullOrEmpty(code) ? string.Empty : $" (code {code})");
                    return GenPollResult.Failed(SecretScrubber.Scrub(text, new[] { key }));
            }
        }

        public Task<bool> CancelAsync(GenRemoteTask task, string key, CancellationToken cancellation) => Task.FromResult(false);

        /// <summary>Uploads a local .png/.jpg (`POST /files`, multipart field `file`) and returns its `file_token`.</summary>
        private async Task<string> UploadAsync(string absolutePath, string key, CancellationToken cancellation)
        {
            var boundary = "ucli-" + Guid.NewGuid().ToString("N");
            var request = new GenHttpRequest
            {
                Method = "POST",
                Url = Base + "/files",
                ContentType = "multipart/form-data; boundary=" + boundary,
                Body = Multipart(boundary, Path.GetFileName(absolutePath), GenLocalImage.MimeOf(absolutePath), File.ReadAllBytes(absolutePath)),
            };
            var response = await GenProviderHttp.SendAsync(_http, request, Host, "Bearer", key, Label + " upload", cancellation);
            var token = (ParseOk(response, key, "upload")["data"] as JObject)?["file_token"]?.ToString();
            if (string.IsNullOrEmpty(token)) throw GenProviderHttp.Fail("Tripo upload returned no file_token: " + GenProviderHttp.Detail(response.Text, key), key);
            return token;
        }

        /// <summary>One `file` part of multipart/form-data.</summary>
        public static byte[] Multipart(string boundary, string fileName, string mime, byte[] bytes)
        {
            var safeName = new StringBuilder();
            foreach (var c in fileName ?? "image") safeName.Append(c == '"' || c == '\r' || c == '\n' || c > 126 ? '_' : c);
            var head = Encoding.UTF8.GetBytes($"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{safeName}\"\r\n" +
                                              $"Content-Type: {mime}\r\n\r\n");
            var tail = Encoding.UTF8.GetBytes($"\r\n--{boundary}--\r\n");
            var body = new byte[head.Length + bytes.Length + tail.Length];
            Buffer.BlockCopy(head, 0, body, 0, head.Length);
            Buffer.BlockCopy(bytes, 0, body, head.Length, bytes.Length);
            Buffer.BlockCopy(tail, 0, body, head.Length + bytes.Length, tail.Length);
            return body;
        }

        /// <summary>A 2xx answer with `code: 0`, else Tripo's `message` (+ `suggestion`) with the HTTP status and code.</summary>
        private static JObject ParseOk(GenHttpResponse response, string key, string phase)
        {
            var json = GenProviderHttp.ParseOk(response, key, Label, phase, DetailOf);
            var code = json["code"];
            if (code != null && code.Type != JTokenType.Null && code.ToString() != "0")
                throw GenProviderHttp.Fail($"Tripo {phase} failed (code {GenProviderHttp.Detail(code.ToString(), key)}): {GenProviderHttp.Detail(DetailOf(json), key)}", key);
            return json;
        }

        private static string DetailOf(JObject json)
        {
            var message = json["message"]?.ToString() ?? json["error"]?.ToString();
            var code = json["code"]?.ToString();
            var suggestion = json["suggestion"]?.ToString();
            var text = string.IsNullOrEmpty(message) ? "(no message)" : message;
            if (!string.IsNullOrEmpty(code)) text += $" [code {code}]";
            if (!string.IsNullOrEmpty(suggestion)) text += " " + suggestion;
            return text;
        }
    }
}
