using System;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UProfiler = UnityEngine.Profiling.Profiler;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`prof get-object-memory`: the runtime memory of a scene GameObject (name, path or instance id) or of an asset.</summary>
    internal static class ObjectMemoryOps
    {
        public static UcliToolResult Get(JObject p)
        {
            var path = ParamReader.TextOf(p, "object_path");
            if (string.IsNullOrEmpty(path)) return UcliToolResult.Fail("'object_path' parameter is required.");
            var go = TargetResolver.FindTarget(path.TrimStart('/'), null);
            if (go != null) return Describe(go, path, "scene_hierarchy");
            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            if (asset != null) return Describe(asset, path, "asset_database");
            return UcliToolResult.Fail($"Object not found at path '{path}'. Try a scene hierarchy path (e.g. /Player/Mesh) or an asset path " +
                                       "(e.g. Assets/Textures/hero.png).");
        }

        private static UcliToolResult Describe(UnityEngine.Object target, string path, string source)
        {
            var bytes = UProfiler.GetRuntimeMemorySizeLong(target);
            var data = new JObject
            {
                ["object_name"] = target.name,
                ["object_type"] = target.GetType().Name,
                ["size_bytes"] = bytes,
                ["size_mb"] = Math.Round(bytes / (1024.0 * 1024.0), 3),
                ["source"] = source,
            };
            return UcliToolResult.Ok(data, $"Memory for '{path}'.");
        }
    }
}
