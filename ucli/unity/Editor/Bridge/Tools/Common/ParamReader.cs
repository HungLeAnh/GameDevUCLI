using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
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

        /// <summary>
        /// The first present, non-null token among the key and its snake_case / camelCase spellings (`source_asset` and
        /// `sourceAsset` are one key); null when none is given. Keys typed as `key=value` arrive in either spelling.
        /// </summary>
        public static JToken Token(JObject parameters, string key)
        {
            if (parameters == null) return null;
            foreach (var spelling in Spellings(key))
            {
                var token = parameters[spelling];
                if (token != null && token.Type != JTokenType.Null) return token;
            }
            return null;
        }

        /// <summary>The key's value as text, under any of its spellings; null when absent or null.</summary>
        public static string TextOf(JObject parameters, string key) => Token(parameters, key)?.ToString();

        /// <summary>Like <see cref="Flag"/>, under any spelling of the key.</summary>
        public static bool? FlagOf(JObject parameters, string key)
        {
            var token = Token(parameters, key);
            if (token == null) return null;
            if (token.Type == JTokenType.Boolean) return (bool)token;
            return bool.TryParse(token.ToString(), out var value) ? value : (bool?)null;
        }

        /// <summary>Like <see cref="Int"/>, under any spelling of the key.</summary>
        public static int? IntOf(JObject parameters, string key) => Paging.IntOf(Token(parameters, key));

        /// <summary>
        /// A JSON array or object given as such or as a JSON string (`patches=[...]` typed on a command line arrives parsed,
        /// one sent as text does not); anything else is returned as it is. Null when the key is absent.
        /// </summary>
        public static JToken Structured(JObject parameters, string key) => Structured(Token(parameters, key));

        /// <summary>Like <see cref="Structured(JObject, string)"/> for a token already read.</summary>
        public static JToken Structured(JToken token)
        {
            if (token == null || token.Type != JTokenType.String) return token;
            var text = token.ToString().TrimStart();
            if (!text.StartsWith("[") && !text.StartsWith("{")) return token;
            try
            {
                return JToken.Parse(text);
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return token;
            }
        }

        /// <summary>A list of strings from a JSON array, a JSON-array string or a comma-separated string; empty when absent.</summary>
        public static string[] Strings(JObject parameters, string key)
        {
            var token = Structured(parameters, key);
            if (token == null) return new string[0];
            if (token is JArray array) return array.Select(item => item.ToString()).ToArray();
            return token.ToString().Split(new[] { ',' }, System.StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Trim()).Where(part => part.Length > 0).ToArray();
        }

        private static IEnumerable<string> Spellings(string key)
        {
            yield return key;
            var snake = Regex.Replace(key, "([a-z0-9])([A-Z])", "$1_$2").ToLowerInvariant();
            if (snake != key) yield return snake;
            if (key.Contains("_"))
            {
                var parts = key.Split('_');
                var camel = parts[0] + string.Concat(parts.Skip(1).Select(part => part.Length == 0 ? part : char.ToUpperInvariant(part[0]) + part.Substring(1)));
                if (camel != key) yield return camel;
            }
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
