using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>A Unity object named in JSON: null (clears), an asset path, a GUID, an instance id, or `{guid}` / `{path}` / `{instanceID}`.</summary>
    internal static class ObjectReferences
    {
        private static readonly Regex Guid = new Regex("^[0-9a-fA-F]{32}$");

        /// <summary>True with the object (null for a JSON null); false with the reason when nothing matches.</summary>
        public static bool TryResolve(JToken token, out UnityEngine.Object target, out string message)
        {
            target = null;
            message = null;
            if (token == null || token.Type == JTokenType.Null) return true;
            if (token is JObject obj) return TryResolveObject(obj, out target, out message);
            if (token.Type == JTokenType.Integer)
            {
                target = ObjectIds.Resolve(token.Value<int>());
                return Found(target, token.ToString(), out message);
            }
            var text = token.ToString();
            if (text.Length == 0) return true;
            var path = Guid.IsMatch(text) ? AssetDatabase.GUIDToAssetPath(text) : (AssetPaths.TryNormalize(text, out var normalised) ? normalised : null);
            target = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            return Found(target, text, out message);
        }

        private static bool TryResolveObject(JObject obj, out UnityEngine.Object target, out string message)
        {
            target = null;
            var guid = obj["guid"]?.ToString();
            var path = obj["path"]?.ToString();
            if (!string.IsNullOrEmpty(guid)) path = AssetDatabase.GUIDToAssetPath(guid);
            else if (!string.IsNullOrEmpty(path) && AssetPaths.TryNormalize(path, out var normalised)) path = normalised;
            if (!string.IsNullOrEmpty(path)) target = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            else if (obj["instanceID"] != null) target = ObjectIds.Resolve(obj["instanceID"].Value<int>());
            return Found(target, obj.ToString(Newtonsoft.Json.Formatting.None), out message);
        }

        private static bool Found(UnityEngine.Object target, string description, out string message)
        {
            message = target == null ? $"Could not resolve object reference: {description}" : null;
            return target != null;
        }
    }
}
