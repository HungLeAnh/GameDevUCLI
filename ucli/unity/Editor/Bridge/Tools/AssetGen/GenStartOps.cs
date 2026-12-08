using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The `gen` commands that call a provider: `gen image|audio|model` and `gen import` start a job and answer pending
    /// (MCP's start reply: `{job_id, provider, status: "pending"}`, polled through `gen.<family>-status`);
    /// `gen import-search|import-preview` read the library and answer `{provider, results}` / `{provider, uid, preview}`,
    /// pending under their own wire type while the read is in flight. Every request is checked (provider, key, prompt,
    /// image, folder) before any provider is called; the key is read here and handed to the job's runner only.
    /// </summary>
    internal sealed class GenStartOps
    {
        public const string Sketchfab = "sketchfab";
        public const string SearchType = "gen.import-search";
        public const string PreviewType = "gen.import-preview";
        public const double QueryPollSeconds = 1.0;
        public const string NoTransportError = "gen has no HTTP transport here; provider calls are disabled.";

        private static readonly string[] ModelFormats = { "glb", "fbx", "obj" };

        private readonly Func<KeyStore> _keys;
        private readonly Func<GenJobStore> _jobs;
        private readonly Func<GenQueryStore> _queries;
        private readonly IModelImportBackend _backend;
        private readonly Func<IHttpTransport> _transport;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;
        private readonly Func<DateTime> _now;

        /// <param name="transport">The HTTP transport provider calls go through; null disables every provider call.</param>
        public GenStartOps(Func<KeyStore> keys, Func<GenJobStore> jobs, Func<GenQueryStore> queries, IModelImportBackend backend,
            Func<IHttpTransport> transport, Func<TimeSpan, CancellationToken, Task> delay = null, Func<DateTime> now = null)
        {
            _keys = keys;
            _jobs = jobs;
            _queries = queries;
            _backend = backend;
            _transport = transport;
            _delay = delay;
            _now = now;
        }

        /// <summary>The Editor's ops: platform keys, the session's stores, the AssetDatabase, UnityWebRequest.</summary>
        public static GenStartOps ForEditor() => new GenStartOps(() => KeyStore.Current, () => GenJobStore.Session, () => GenQueryStore.Session,
            new UnityModelImportBackend(), () => new UnityWebRequestTransport());

        /// <summary>The adapter for a provider of a family; null when the family has no such provider.</summary>
        public static IGenProvider ProviderFor(string family, string providerId, IHttpTransport http)
        {
            switch (family + ":" + providerId)
            {
                case "image:fal": return new FalProvider(http, GenProviders.Image);
                case "audio:fal": return new FalProvider(http, GenProviders.Audio);
                case "image:openrouter": return new OpenRouterProvider(http);
                case "model:meshy": return new MeshyProvider(http);
                case "model:tripo": return new TripoProvider(http);
                case "import:sketchfab": return new SketchfabProvider(http);
                default: return null;
            }
        }

        public static string DefaultProvider(string family) => family == GenProviders.Model ? "tripo" : family == GenOps.ImportFamily ? Sketchfab : "fal";

        /// <summary>Where results land when no folder is given: Assets/Generated/{Images|Audio|Models|Sketchfab}.</summary>
        public static string Subfolder(string family)
        {
            switch (family)
            {
                case GenProviders.Image: return "Images";
                case GenProviders.Audio: return "Audio";
                case GenProviders.Model: return "Models";
                default: return "Sketchfab";
            }
        }

        /// <summary>`gen image|audio|model`: checks the request, starts the job, answers pending.</summary>
        public UcliToolResult Generate(string family, JObject parameters)
        {
            var provider = (Blank(ParamReader.TextOf(parameters, "provider")) ?? DefaultProvider(family)).Trim().ToLowerInvariant();
            if (!GenProviders.OfKind(family).Any(info => info.Id == provider)) return UcliToolResult.Fail($"Unknown {family} provider '{provider}'.");
            if (!_keys().TryGet(provider, out var key)) return UcliToolResult.Fail(GenProviders.MissingKeyMessage(provider));

            var request = new GenRequest
            {
                Family = family,
                Provider = provider,
                Prompt = ParamReader.TextOf(parameters, "prompt"),
                Model = Blank(ParamReader.TextOf(parameters, "model")),
            };
            if (family == GenProviders.Audio)
            {
                if (string.IsNullOrWhiteSpace(request.Prompt)) return UcliToolResult.Fail("'prompt' is required for audio generation.");
                request.Duration = GenOps.ReadFloat(parameters, "duration") ?? 0f;
                if (!ResolveFolder(parameters, family, request, out var audioError)) return UcliToolResult.Fail(audioError);
            }
            else
            {
                request.Mode = (Blank(ParamReader.TextOf(parameters, "mode")) ?? "text").Trim().ToLowerInvariant();
                request.ImageUrl = Blank(ParamReader.TextOf(parameters, "imageUrl"));
                if (!ResolveFolder(parameters, family, request, out var folderError)) return UcliToolResult.Fail(folderError);
                if (request.Mode != "text" && request.Mode != "image") return UcliToolResult.Fail("'mode' must be 'text' or 'image'.");
                if (request.Mode == "text" && string.IsNullOrWhiteSpace(request.Prompt)) return UcliToolResult.Fail("'prompt' is required for text mode.");
                if (request.Mode == "image" && request.ImageUrl == null)
                {
                    var imagePath = Blank(ParamReader.TextOf(parameters, "imagePath"));
                    if (imagePath == null) return UcliToolResult.Fail("image mode requires 'image_url' or 'image_path'.");
                    if (!GenLocalImage.TryResolve(imagePath, _backend.ToAbsolute, out var absolute, out var imageError)) return UcliToolResult.Fail(imageError);
                    if (provider == "tripo" && GenLocalImage.MimeOf(absolute) != "image/png" && GenLocalImage.MimeOf(absolute) != "image/jpeg")
                        return UcliToolResult.Fail("Tripo uploads accept .png, .jpg or .jpeg only.");
                    request.ImagePath = absolute;
                }
                if (family == GenProviders.Image)
                {
                    request.Transparent = ParamReader.FlagOf(parameters, "transparent") ?? false;
                    request.AsSprite = ParamReader.FlagOf(parameters, "asSprite") ?? true;
                    request.Width = ParamReader.IntOf(parameters, "width") ?? 0;
                    request.Height = ParamReader.IntOf(parameters, "height") ?? 0;
                }
                else
                {
                    request.Format = (Blank(ParamReader.TextOf(parameters, "format")) ?? "glb").Trim().TrimStart('.').ToLowerInvariant();
                    if (Array.IndexOf(ModelFormats, request.Format) < 0)
                        return UcliToolResult.Fail($"Unsupported model format '{request.Format}'. Use glb, fbx or obj.");
                    if (provider == "tripo" && request.Format != "glb")
                        return UcliToolResult.Fail("Tripo returns .glb only; use --format glb, or --provider meshy for fbx/obj.");
                    var size = GenOps.ReadFloat(parameters, "targetSize") ?? 1f;
                    request.TargetSize = size <= 0f ? 1f : size;
                    request.Texture = ParamReader.FlagOf(parameters, "texture") ?? true;
                    request.Tier = Blank(ParamReader.TextOf(parameters, "tier"));
                }
            }
            request.Name = NameOf(parameters, request.Prompt);
            if (!Start(family, provider, request, key, out var job, out var error)) return UcliToolResult.Fail(error);
            var label = family == GenProviders.Image ? "Image" : family == GenProviders.Audio ? "Audio" : "3D";
            return UcliToolResult.Pending(job.JobId, GenOps.StatusType(family), GenOps.PollSeconds(family),
                new JObject { ["job_id"] = job.JobId, ["provider"] = provider, ["status"] = "pending" },
                $"{label} generation started with '{provider}'. Poll the status action with this job_id.");
        }

        /// <summary>`gen import`: downloads a Sketchfab model as a job (the archive is unpacked and imported, with its attribution).</summary>
        public UcliToolResult Import(JObject parameters)
        {
            var uid = Blank(ParamReader.TextOf(parameters, "uid"));
            if (uid == null) return UcliToolResult.Fail("'uid' is required for import.");
            if (!SketchfabProvider.IsValidUid(uid)) return UcliToolResult.Fail($"Invalid Sketchfab uid '{GenProviderHttp.Truncate(uid)}'.");
            var request = new GenRequest { Family = GenOps.ImportFamily, Provider = Sketchfab, Uid = uid };
            if (!ResolveFolder(parameters, GenOps.ImportFamily, request, out var folderError)) return UcliToolResult.Fail(folderError);
            if (!_keys().TryGet(Sketchfab, out var key)) return UcliToolResult.Fail(GenProviders.MissingKeyMessage(Sketchfab));
            var size = GenOps.ReadFloat(parameters, "targetSize") ?? 1f;
            request.TargetSize = size <= 0f ? 1f : size;
            request.Name = NameOf(parameters, uid);
            if (!Start(GenOps.ImportFamily, Sketchfab, request, key, out var job, out var error)) return UcliToolResult.Fail(error);
            return UcliToolResult.Pending(job.JobId, GenOps.StatusType(GenOps.ImportFamily), GenOps.PollSeconds(GenOps.ImportFamily),
                new JObject { ["job_id"] = job.JobId, ["provider"] = Sketchfab, ["status"] = "pending" },
                $"Sketchfab import started for '{uid}'. Poll the status action with this job_id.");
        }

        /// <summary>`gen import-search`: `{provider, results}` with Sketchfab's raw answer (results + cursors).</summary>
        public UcliToolResult Search(JObject parameters)
        {
            var jobId = Blank(ParamReader.TextOf(parameters, "job_id"));
            if (jobId != null) return Collect(jobId, SearchType);
            var query = ParamReader.TextOf(parameters, "query");
            if (string.IsNullOrWhiteSpace(query)) return UcliToolResult.Fail("'query' is required for search.");
            if (!_keys().TryGet(Sketchfab, out var key)) return UcliToolResult.Fail(GenProviders.MissingKeyMessage(Sketchfab));
            var http = _transport?.Invoke();
            if (http == null) return UcliToolResult.Fail(NoTransportError);
            var categories = string.Join(",", ParamReader.Strings(parameters, "categories"));
            var downloadable = ParamReader.FlagOf(parameters, "downloadable") ?? true;
            var count = ParamReader.IntOf(parameters, "count");
            var cursor = Blank(ParamReader.TextOf(parameters, "cursor"));
            var read = Read(key, async () =>
            {
                var raw = await new SketchfabProvider(http).SearchAsync(query, categories, downloadable, count, cursor, key, CancellationToken.None);
                return UcliToolResult.Ok(new JObject { ["provider"] = Sketchfab, ["results"] = ParseOrRaw(raw) }, $"Search results for '{query}'.");
            });
            return Answer(read, SearchType, $"Searching Sketchfab for '{query}'...");
        }

        /// <summary>`gen import-preview`: `{provider, uid, preview}` with the model's raw details.</summary>
        public UcliToolResult Preview(JObject parameters)
        {
            var jobId = Blank(ParamReader.TextOf(parameters, "job_id"));
            if (jobId != null) return Collect(jobId, PreviewType);
            var uid = Blank(ParamReader.TextOf(parameters, "uid"));
            if (uid == null) return UcliToolResult.Fail("'uid' is required for preview.");
            if (!_keys().TryGet(Sketchfab, out var key)) return UcliToolResult.Fail(GenProviders.MissingKeyMessage(Sketchfab));
            var http = _transport?.Invoke();
            if (http == null) return UcliToolResult.Fail(NoTransportError);
            var read = Read(key, async () =>
            {
                var raw = await new SketchfabProvider(http).PreviewAsync(uid, key, CancellationToken.None);
                return UcliToolResult.Ok(new JObject { ["provider"] = Sketchfab, ["uid"] = uid, ["preview"] = ParseOrRaw(raw) }, $"Preview for '{uid}'.");
            });
            return Answer(read, PreviewType, $"Fetching Sketchfab model '{uid}'...");
        }

        private bool Start(string family, string provider, GenRequest request, string key, out GenJob job, out string error)
        {
            job = null;
            error = null;
            var http = _transport?.Invoke();
            if (http == null)
            {
                error = NoTransportError;
                return false;
            }
            var adapter = ProviderFor(family, provider, http);
            if (adapter == null)
            {
                error = $"Unknown {family} provider '{provider}'.";
                return false;
            }
            var store = _jobs();
            job = store.Start(family == GenOps.ImportFamily ? GenProviders.Marketplace : family, provider);
            var runner = new GenJobRunner(store, new GenResultWriter(_backend, _now), http, _delay, _now);
            ObserveFaults(runner.RunAsync(job, adapter, request, key)); // runs on; status reports it
            return true;
        }

        private bool ResolveFolder(JObject parameters, string family, GenRequest request, out string error)
        {
            var ok = GenOutputPaths.TryResolveFolder(ParamReader.TextOf(parameters, "outputFolder"), Subfolder(family), out var folder, out error);
            request.OutputFolder = folder;
            return ok;
        }

        /// <summary>A read whose failure becomes a tool error scrubbed of the key (it never throws).</summary>
        private static Task<UcliToolResult> Read(string key, Func<Task<UcliToolResult>> read)
        {
            async Task<UcliToolResult> Guard()
            {
                try
                {
                    return await read();
                }
                catch (Exception exception)
                {
                    return UcliToolResult.Fail(SecretScrubber.Scrub(exception.Message, new[] { key }));
                }
            }
            return Guard();
        }

        /// <summary>The read's answer when it is already in, else pending under a new id polled through <paramref name="wireType"/>.</summary>
        private UcliToolResult Answer(Task<UcliToolResult> read, string wireType, string waiting)
        {
            if (read.IsCompleted) return read.Result;
            var id = _queries().Add(read);
            return UcliToolResult.Pending(id, wireType, QueryPollSeconds, new JObject { ["job_id"] = id }, waiting);
        }

        private UcliToolResult Collect(string jobId, string wireType)
        {
            var store = _queries();
            if (!store.TryGet(jobId, out var read))
                return UcliToolResult.Fail($"No search or preview found with ID '{jobId}' (an editor reload forgets them); run it again.");
            if (!read.IsCompleted)
                return UcliToolResult.Pending(jobId, wireType, QueryPollSeconds, new JObject { ["job_id"] = jobId }, "Waiting for Sketchfab...");
            store.Remove(jobId);
            return read.Result;
        }

        private static void ObserveFaults(Task task) =>
            task.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);

        private static string NameOf(JObject parameters, string fallback) => Blank(ParamReader.TextOf(parameters, "name")) ?? fallback;

        private static string Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text;

        private static JToken ParseOrRaw(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                return JToken.Parse(json);
            }
            catch (Exception)
            {
                return json;
            }
        }
    }
}
