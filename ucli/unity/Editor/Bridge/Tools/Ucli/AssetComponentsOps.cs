using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`asset components`: the components on a prefab asset's root, as `[{typeName, instanceID}]`. params: path.</summary>
    internal static class AssetComponentsOps
    {
        public static UcliToolResult Run(JObject parameters)
        {
            var raw = parameters?["path"]?.ToString();
            if (string.IsNullOrWhiteSpace(raw)) return UcliToolResult.Fail("'path' is required for get_components.");
            if (!AssetPaths.TryNormalize(raw, out var path)) return UcliToolResult.Fail(AssetPaths.Refusal(raw, $"Invalid asset path '{raw}'. Path traversal sequences are not allowed."));
            if (string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path))) return UcliToolResult.Fail($"Asset not found at path: {path}");

            var asset = AssetDatabase.LoadAssetAtPath<Object>(path);
            if (asset == null) return UcliToolResult.Fail($"Failed to load asset at path: {path}");
            if (asset is Component)
                return UcliToolResult.Fail($"Asset at '{path}' is a Component ({asset.GetType().FullName}), not a GameObject. Components are retrieved from a GameObject.");
            if (!(asset is GameObject root))
                return UcliToolResult.Fail($"Asset at '{path}' is not a GameObject (Type: {asset.GetType().FullName}). Cannot get components from this asset type.");

            var components = new JArray();
            foreach (var component in root.GetComponents<Component>())
            {
                if (component == null) continue; // a script that cannot be loaded leaves a null slot
                components.Add(new JObject { ["typeName"] = component.GetType().FullName, ["instanceID"] = ObjectIds.Of(component) });
            }
            return UcliToolResult.Ok(components, $"Found {components.Count} component(s) on asset '{path}'.");
        }
    }
}
