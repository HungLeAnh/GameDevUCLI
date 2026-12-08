using System;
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

        /// <summary>A bool, or the strings "true"/"false" in any case, under any spelling of the key; null when absent or not a bool.</summary>
        public static bool? FlagOf(JObject parameters, string key) => BoolValue(Token(parameters, key));

        /// <summary>An int from a number or numeric string, under any spelling of the key; null when absent or neither.</summary>
        public static int? IntOf(JObject parameters, string key) => IntValue(Token(parameters, key));

        /// <summary>
        /// A float from a JSON number, or from text read in the invariant culture (`1.5`; `1,5` is not a number); null for
        /// anything else. A number token is read as a number, never through its text (its text follows the current culture).
        /// </summary>
        public static float? FloatValue(JToken token)
        {
            if (IsNumber(token)) return (float)token;
            if (token == null || token.Type != JTokenType.String) return null;
            return float.TryParse((string)token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : (float?)null;
        }

        /// <summary>
        /// An int from a JSON integer, a JSON number with a fraction treated as <paramref name="fraction"/> says, or invariant
        /// integer text; null for anything else, and for a number outside the int range.
        /// </summary>
        public static int? IntValue(JToken token, IntFraction fraction = IntFraction.WholeOnly)
        {
            if (token == null) return null;
            if (token.Type == JTokenType.Integer) return (int)token;
            if (token.Type == JTokenType.String)
            {
                return int.TryParse((string)token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : (int?)null;
            }
            if (token.Type != JTokenType.Float) return null;
            var number = (double)token;
            if (fraction == IntFraction.Truncate) number = Math.Truncate(number);
            else if (fraction == IntFraction.RoundToEven) number = Math.Round(number, MidpointRounding.ToEven);
            else if (number != Math.Floor(number)) return null;
            return number >= int.MinValue && number <= int.MaxValue ? (int)number : (int?)null;
        }

        /// <summary>A JSON bool, or the text "true"/"false" in any case; null for anything else.</summary>
        public static bool? BoolValue(JToken token)
        {
            if (token == null) return null;
            if (token.Type == JTokenType.Boolean) return (bool)token;
            return token.Type == JTokenType.String && bool.TryParse((string)token, out var value) ? value : (bool?)null;
        }

        /// <summary>A bool from JSON true/false, "true"/"false", "1"/"0", "yes"/"no", "on"/"off" or a number; null when absent or none of these.</summary>
        public static bool? LenientBoolValue(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return null;
            if (token.Type == JTokenType.Boolean) return (bool)token;
            if (token.Type == JTokenType.Integer || token.Type == JTokenType.Float) return token.Value<double>() != 0;
            switch (token.ToString().Trim().ToLowerInvariant())
            {
                case "true": case "1": case "yes": case "on": return true;
                case "false": case "0": case "no": case "off": return false;
                default: return null;
            }
        }

        /// <summary>An enum member by name (any case), or any value by number; false when the token is neither.</summary>
        public static bool TryEnumValue<T>(JToken token, out T value) where T : struct
        {
            value = default(T);
            if (token == null || token.Type == JTokenType.Null) return false;
            var text = token.Type == JTokenType.Integer ? ((long)token).ToString(CultureInfo.InvariantCulture) : token.ToString().Trim();
            if (Enum.TryParse(text, true, out T named) && Enum.IsDefined(typeof(T), named))
            {
                value = named;
                return true;
            }
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)) return false;
            value = (T)Enum.ToObject(typeof(T), number);
            return true;
        }

        /// <summary><see cref="FloatValue"/>, or an ArgumentException naming <paramref name="name"/>.</summary>
        public static float RequireFloat(JToken token, string name) =>
            FloatValue(token) ?? throw new ArgumentException($"'{name}' must be a number, got '{token}'.");

        /// <summary><see cref="IntValue"/> (whole numbers only), or an ArgumentException naming <paramref name="name"/>.</summary>
        public static int RequireInt(JToken token, string name) =>
            IntValue(token) ?? throw new ArgumentException($"'{name}' must be an integer, got '{token}'.");

        /// <summary><see cref="BoolValue"/>, or an ArgumentException naming <paramref name="name"/>.</summary>
        public static bool RequireBool(JToken token, string name) =>
            BoolValue(token) ?? throw new ArgumentException($"'{name}' must be true or false, got '{token}'.");

        /// <summary>A JSON string, or JSON null for a missing text.</summary>
        public static JToken TextOrNull(string text) => text == null ? JValue.CreateNull() : new JValue(text);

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
                var value = FloatValue(items[i]);
                if (value == null) return false;
                parts[i] = value.Value;
            }
            return true;
        }

        private static bool IsNumber(JToken token) => token != null && (token.Type == JTokenType.Integer || token.Type == JTokenType.Float);
    }
}
