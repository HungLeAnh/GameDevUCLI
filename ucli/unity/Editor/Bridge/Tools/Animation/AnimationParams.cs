using System;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The numbers, flags and null-able texts the `anim` commands read from params and write to replies. A value that is
    /// given but is not what the key needs throws, which the bridge answers as a tool error naming the key.
    /// </summary>
    internal static class AnimationParams
    {
        /// <summary>The key's value as a float, under any spelling of the key; null when absent or null.</summary>
        public static float? Float(JObject parameters, string key)
        {
            var token = ParamReader.Token(parameters, key);
            return token == null ? (float?)null : ToFloat(token, key);
        }

        public static float ToFloat(JToken token, string name)
        {
            if (token.Type == JTokenType.Float || token.Type == JTokenType.Integer) return (float)token;
            if (float.TryParse(token.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return value;
            throw new ArgumentException($"'{name}' must be a number, got '{token}'.");
        }

        public static int ToInt(JToken token, string name)
        {
            if (token.Type == JTokenType.Integer) return (int)token;
            if (int.TryParse(token.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) return value;
            throw new ArgumentException($"'{name}' must be an integer, got '{token}'.");
        }

        public static bool ToBool(JToken token, string name)
        {
            if (token.Type == JTokenType.Boolean) return (bool)token;
            if (bool.TryParse(token.ToString(), out var value)) return value;
            throw new ArgumentException($"'{name}' must be true or false, got '{token}'.");
        }

        /// <summary>A float as the replies' messages print it: invariant culture, no trailing zeros (`0.1`, `1`).</summary>
        public static string Num(float value) => value.ToString(CultureInfo.InvariantCulture);

        /// <summary>A JSON string, or JSON null for a missing text.</summary>
        public static JToken TextOrNull(string text) => text == null ? JValue.CreateNull() : new JValue(text);
    }
}
