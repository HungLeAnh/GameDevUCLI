using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Puts a finished result into the project: the file type is checked against the family's allowlist
    /// (<see cref="GenUrlPolicy.IsAllowedResultExtension"/>) before a byte is written, the file gets a free name in the
    /// request's folder, and it is imported with the family's settings (image: sprite / transparency; audio: load type;
    /// model: <see cref="GenModelImporter"/>). A Sketchfab import also gets <see cref="SketchfabProvider.AttributionFile"/>
    /// next to the model.
    /// </summary>
    internal sealed class GenResultWriter
    {
        private readonly IModelImportBackend _backend;
        private readonly Func<DateTime> _now;

        public GenResultWriter(IModelImportBackend backend, Func<DateTime> now = null)
        {
            _backend = backend;
            _now = now ?? (() => DateTime.UtcNow);
        }

        /// <summary>The kind whose allowlist a family's results are checked against.</summary>
        public static string KindOf(string family) => family == GenOps.ImportFamily ? GenProviders.Marketplace : family;

        public GenImportResult Write(GenRequest request, byte[] bytes, string extension, JObject metadata)
        {
            var ext = (extension ?? string.Empty).TrimStart('.').ToLowerInvariant();
            if (!GenUrlPolicy.IsAllowedResultExtension(KindOf(request.Family), ext))
                return GenImportResult.Fail($"provider returned a disallowed file type '.{GenProviderHttp.Truncate(ext)}'");
            if (bytes == null || bytes.Length == 0) return GenImportResult.Fail("Provider succeeded but returned no result data.");
            var stem = GenOutputPaths.SafeStem(request.Name, "asset");
            switch (request.Family)
            {
                case GenProviders.Image:
                    return WriteAndImport(request.OutputFolder, stem, ext, bytes, path => _backend.ApplyImageSettings(path, request.AsSprite, request.Transparent),
                        "Imported the image but Unity did not register it as an asset.");
                case GenProviders.Audio:
                    return WriteAndImport(request.OutputFolder, stem, ext, bytes, _backend.ApplyAudioSettings,
                        "Imported the audio but Unity did not register it as an asset.");
                default:
                    var result = new GenModelImporter(_backend).ImportBytes(bytes, request.OutputFolder, stem, ext, null, request.TargetSize);
                    if (result.IsSuccess && request.Family == GenOps.ImportFamily) WriteAttribution(result.AssetPath, request.Uid, metadata);
                    return result;
            }
        }

        private GenImportResult WriteAndImport(string folder, string stem, string ext, byte[] bytes, Action<string> settings, string unregistered)
        {
            _backend.EnsureFolder(folder);
            var path = GenOutputPaths.UniqueFile(folder, stem, ext, candidate => File.Exists(_backend.ToAbsolute(candidate)));
            File.WriteAllBytes(_backend.ToAbsolute(path), bytes);
            _backend.Import(path, false);
            settings(path);
            var guid = _backend.GuidOf(path);
            return string.IsNullOrEmpty(guid) ? GenImportResult.Fail(unregistered) : new GenImportResult { AssetPath = path, AssetGuid = guid };
        }

        private void WriteAttribution(string modelPath, string uid, JObject metadata)
        {
            var slash = modelPath.LastIndexOf('/');
            var folder = slash > 0 ? modelPath.Substring(0, slash) : modelPath;
            var path = GenOutputPaths.UniqueFile(folder, Path.GetFileNameWithoutExtension(SketchfabProvider.AttributionFile), "txt",
                candidate => File.Exists(_backend.ToAbsolute(candidate)));
            File.WriteAllText(_backend.ToAbsolute(path), SketchfabProvider.Attribution(uid, metadata, _now()));
            _backend.Import(path, false);
        }
    }
}
