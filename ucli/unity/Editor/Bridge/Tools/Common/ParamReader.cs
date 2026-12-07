using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Typed reads of request params: an absent or null key reads as "not given", never as a default.</summary>
    internal static class ParamReader
    {
        /// <summary>The key's value as text; null when the key is absent or null.</summary>
        public static string Text(JObject parameters, string key)
        {
            var token = parameters?[key];
            return token == null || token.Type == JTokenType.Null ? null : token.ToString();
        }

        /// <summary>A bool, or the strings "true"/"false" in any case; null when absent or not a bool.</summary>
        public static bool? Flag(JObject parameters, string key)
        {
            var token = parameters?[key];
            if (token == null || token.Type == JTokenType.Null) return null;
            if (token.Type == JTokenType.Boolean) return (bool)token;
            return bool.TryParse(token.ToString(), out var value) ? value : (bool?)null;
        }

        /// <summary>An int from a number or numeric string; null when absent or neither.</summary>
        public static int? Int(JObject parameters, string key) => Paging.IntOf(parameters?[key]);

        /// <summary>A vector from `[x,y,z]`, `{x,y,z}` or `"x,y,z"`. Absent/null is success with no value in <paramref name="error"/>.</summary>
        public static bool TryVector3(JToken token, out Vector3? vector, out string error)
        {
            vector = null;
            error = null;
            if (token == null || token.Type == JTokenType.Null) return true;
            if (TryComponents(token, out var parts) && parts.Length == 3)
            {
                vector = new Vector3(parts[0], parts[1], parts[2]);
                return true;
            }
            error = $"Invalid vector {token.ToString(Newtonsoft.Json.Formatting.None)}: use [x,y,z], {{\"x\":..,\"y\":..,\"z\":..}} or \"x,y,z\".";
            return false;
        }

        private static bool TryComponents(JToken token, out float[] parts)
        {
            parts = null;
            switch (token)
            {
                case JArray array:
                    return TryFloats(array, out parts);
                case JObject obj when obj["x"] != null && obj["y"] != null && obj["z"] != null:
                    return TryFloats(new JArray(obj["x"], obj["y"], obj["z"]), out parts);
                case JValue value when value.Type == JTokenType.String:
                    return TryFloats(new JArray(value.ToString().Split(',')), out parts);
                default:
                    return false;
            }
        }

        private static bool TryFloats(JArray items, out float[] parts)
        {
            parts = new float[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                if (!float.TryParse(items[i].ToString().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out parts[i])) return false;
            }
            return true;
        }
    }
}
