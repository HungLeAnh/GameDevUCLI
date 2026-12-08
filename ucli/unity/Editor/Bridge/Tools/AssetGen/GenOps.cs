using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The `gen` commands that call no provider: provider listings, job status and cancel (all families share one job
    /// store), remove-background (not implemented, as before) and import-file. Replies keep MCP for Unity's data shapes
    /// (`{providers:[{id,kind,configured,capabilities}]}`, `{state, asset_path, asset_guid, progress}`, …).
    /// </summary>
    internal sealed class GenOps
    {
        public const string ImportFamily = "import";
        public const string ImportedSubfolder = "Imported";
        public const string RemoveBackgroundError = "remove_background is not implemented in this version.";

        private readonly Func<KeyStore> _keys;
        private readonly Func<GenJobStore> _jobs;
        private readonly IModelImportBackend _importBackend;

        public GenOps(Func<KeyStore> keys, Func<GenJobStore> jobs, IModelImportBackend importBackend)
        {
            _keys = keys;
            _jobs = jobs;
            _importBackend = importBackend;
        }

        /// <summary>The Editor's ops: the platform key store, the session's job store, the AssetDatabase.</summary>
        public static GenOps ForEditor() => new GenOps(() => KeyStore.Current, () => GenJobStore.Session, new UnityModelImportBackend());

        /// <summary>The wire type a family's jobs are polled with: `gen.image-status`, …, `gen.import-status`.</summary>
        public static string StatusType(string family) => $"gen.{family}-status";

        /// <summary>Seconds between polls: image 2, the others 3.</summary>
        public static double PollSeconds(string family) => family == GenProviders.Image ? 2.0 : 3.0;

        /// <summary>The providers of a family (`import` lists the marketplace), each with whether a key is found.</summary>
        public UcliToolResult Providers(string family)
        {
            var kind = family == ImportFamily ? GenProviders.Marketplace : family;
            var keys = _keys();
            var providers = new JArray();
            foreach (var info in GenProviders.OfKind(kind))
            {
                providers.Add(new JObject
                {
                    ["id"] = info.Id,
                    ["kind"] = info.Kind,
                    ["configured"] = IsConfigured(keys, info.Id),
                    ["capabilities"] = new JArray(info.Capabilities),
                });
            }
            var message = family == ImportFamily ? $"{providers.Count} provider(s)." : $"{providers.Count} {kind} provider(s).";
            return UcliToolResult.Ok(new JObject { ["providers"] = providers }, message);
        }

        /// <summary>A job's state: final replies (done / canceled, or failed as a tool error) or pending while it runs.</summary>
        public UcliToolResult Status(string family, JObject parameters)
        {
            var jobId = ParamReader.TextOf(parameters, "job_id");
            if (string.IsNullOrEmpty(jobId)) return UcliToolResult.Fail("'job_id' is required for status.");
            var job = _jobs().Get(jobId);
            if (job == null) return UcliToolResult.Fail($"No job found with ID '{jobId}'.");
            var import = family == ImportFamily;
            switch (job.State)
            {
                case GenJobState.Done:
                    return UcliToolResult.Ok(new JObject
                    {
                        ["state"] = "done",
                        ["asset_path"] = job.AssetPath,
                        ["asset_guid"] = job.AssetGuid,
                        ["progress"] = 1f,
                    }, import ? $"Import complete: {job.AssetPath}" : $"{Label(family)} generated: {job.AssetPath}");
                case GenJobState.Failed:
                    return UcliToolResult.Fail(job.Error ?? (import ? "Import failed." : "Generation failed."),
                        new JObject { ["state"] = "failed" });
                case GenJobState.Canceled:
                    return UcliToolResult.Ok(new JObject { ["state"] = "canceled" }, import ? "Import canceled." : "Generation canceled.");
                default:
                    var percent = Math.Round(job.Progress * 100f).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return UcliToolResult.Pending(job.JobId, StatusType(family), PollSeconds(family), new JObject
                    {
                        ["job_id"] = job.JobId,
                        ["state"] = job.StateName,
                        ["progress"] = job.Progress,
                    }, $"{(import ? "Import" : Label(family))} {job.StateName} ({percent}%).");
            }
        }

        public UcliToolResult Cancel(JObject parameters)
        {
            var jobId = ParamReader.TextOf(parameters, "job_id");
            if (string.IsNullOrEmpty(jobId)) return UcliToolResult.Fail("'job_id' is required for cancel.");
            return _jobs().RequestCancel(jobId)
                ? UcliToolResult.Ok(null, $"Cancel requested for job '{jobId}'.")
                : UcliToolResult.Fail($"No cancelable job found with ID '{jobId}'.");
        }

        public UcliToolResult RemoveBackground(JObject parameters) => UcliToolResult.Fail(RemoveBackgroundError);

        /// <summary>
        /// Copies a local model file (a path under Assets/ or an absolute path) into the project and imports it:
        /// `{asset_path, asset_guid}`. Placing it in a scene is left to the caller.
        /// </summary>
        public UcliToolResult ImportFile(JObject parameters)
        {
            var source = ParamReader.TextOf(parameters, "sourcePath");
            if (string.IsNullOrWhiteSpace(source)) return UcliToolResult.Fail("'source_path' is required.");
            var absolute = ResolveSource(source);
            if (absolute == null || !File.Exists(absolute)) return UcliToolResult.Fail($"Source file not found: {source}");
            var extension = Path.GetExtension(absolute).ToLowerInvariant();
            if (!GenModelImporter.IsSupported(extension))
                return UcliToolResult.Fail($"Unsupported model extension '{extension}'. Supported: .fbx, .obj, .glb, .gltf, .zip.");
            if (!GenOutputPaths.TryResolveFolder(ParamReader.TextOf(parameters, "outputFolder"), ImportedSubfolder, out var folder, out var folderError))
                return UcliToolResult.Fail(folderError);
            var name = ParamReader.TextOf(parameters, "name");
            var stem = GenOutputPaths.SafeStem(string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(absolute) : name, "model");
            var targetSize = ReadFloat(parameters, "targetSize") ?? 1f;
            var result = new GenModelImporter(_importBackend)
                .ImportCopy(absolute, folder, stem, ParamReader.TextOf(parameters, "animationType"), targetSize);
            if (!result.IsSuccess) return UcliToolResult.Fail(result.Error);
            return UcliToolResult.Ok(new JObject { ["asset_path"] = result.AssetPath, ["asset_guid"] = result.AssetGuid },
                $"Imported model: {result.AssetPath}");
        }

        /// <summary>`Assets/...` is read from the project; anything else is taken as a path on disk. Null when unusable.</summary>
        private string ResolveSource(string source)
        {
            var path = source.Trim().Replace('\\', '/');
            if (path.Equals("Assets", StringComparison.OrdinalIgnoreCase) || path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
            {
                return Array.IndexOf(path.Split('/'), "..") >= 0 ? null : _importBackend.ToAbsolute(path);
            }
            try
            {
                return Path.IsPathRooted(path) ? Path.GetFullPath(path) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool IsConfigured(KeyStore keys, string providerId)
        {
            try
            {
                return keys.Has(providerId);
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static float? ReadFloat(JObject parameters, string key)
        {
            var token = ParamReader.Token(parameters, key);
            if (token == null) return null;
            return float.TryParse(token.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)
                ? value
                : (float?)null;
        }

        private static string Label(string family)
        {
            switch (family)
            {
                case GenProviders.Image: return "Image";
                case GenProviders.Audio: return "Audio";
                case GenProviders.Model: return "3D model";
                default: return "Import";
            }
        }
    }
}
