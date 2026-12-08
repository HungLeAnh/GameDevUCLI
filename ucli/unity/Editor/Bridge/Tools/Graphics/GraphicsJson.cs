using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// JSON values in the shape `gfx` and `prof` replies carry. A float stays a float (written with its shortest round-trip
    /// digits, 0.212 rather than 0.21199999749660492), an enum is its name, a color is `[r,g,b,a]`.
    /// </summary>
    internal static class GraphicsJson
    {
        public static JArray Floats(params float[] values)
        {
            var array = new JArray();
            foreach (var value in values) array.Add(new JValue(value));
            return array;
        }

        public static JArray Of(Color color) => Floats(color.r, color.g, color.b, color.a);

        public static JArray Of(Vector3 vector) => Floats(vector.x, vector.y, vector.z);

        public static JArray Ints(params int[] values)
        {
            var array = new JArray();
            foreach (var value in values) array.Add(value);
            return array;
        }

        public static JArray Strings(IEnumerable<string> values)
        {
            var array = new JArray();
            foreach (var value in values) array.Add(value);
            return array;
        }

        /// <summary>A value read by reflection: null, an enum's name, a number of its own type, a bool or text; anything else via Newtonsoft.</summary>
        public static JToken Value(object value)
        {
            switch (value)
            {
                case null: return JValue.CreateNull();
                case Enum named: return named.ToString();
                case float single: return new JValue(single);
                case double number: return new JValue(number);
                case bool flag: return flag;
                case string text: return text;
                case int whole: return whole;
                case long whole: return whole;
                case uint whole: return whole;
                case ulong whole: return new JValue(whole);
                case Color color: return Of(color);
                case Vector3 vector: return Of(vector);
                case Vector2 vector: return Floats(vector.x, vector.y);
                default:
                    try
                    {
                        return JToken.FromObject(value);
                    }
                    catch (Exception)
                    {
                        return value.ToString();
                    }
            }
        }

        /// <summary>A float from a JSON number or numeric text; null when absent or neither.</summary>
        public static float? FloatOf(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return null;
            if (token.Type == JTokenType.Float || token.Type == JTokenType.Integer) return token.Value<float>();
            return float.TryParse(token.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : (float?)null;
        }

        /// <summary>The key's float under any of its spellings (see <see cref="ParamReader.Token"/>).</summary>
        public static float? FloatOf(JObject parameters, string key) => FloatOf(ParamReader.Token(parameters, key));

        /// <summary>A bool from JSON true/false, "true"/"false", "1"/"0", "yes"/"no" or a number; null when absent or none of these.</summary>
        public static bool? BoolOf(JToken token)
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

        /// <summary>An int from a JSON number or numeric text; null when absent or neither.</summary>
        public static int? IntOf(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return null;
            if (token.Type == JTokenType.Integer) return token.Value<int>();
            if (token.Type == JTokenType.Float) return (int)token.Value<double>();
            return int.TryParse(token.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : (int?)null;
        }

        /// <summary>An enum value by name (any case) or by number; false when it is neither.</summary>
        public static bool TryEnum<T>(JToken token, out T value) where T : struct
        {
            value = default(T);
            if (token == null || token.Type == JTokenType.Null) return false;
            var text = token.ToString().Trim();
            if (Enum.TryParse(text, true, out value) && Enum.IsDefined(typeof(T), value)) return true;
            if (int.TryParse(text, out var number))
            {
                value = (T)Enum.ToObject(typeof(T), number);
                return true;
            }
            return false;
        }

        /// <summary>A color from `[r,g,b]` / `[r,g,b,a]`; null when the token is anything else.</summary>
        public static Color? ColorOf(JToken token)
        {
            if (!(ParamReader.Structured(token) is JArray parts) || parts.Count < 3) return null;
            var r = FloatOf(parts[0]);
            var g = FloatOf(parts[1]);
            var b = FloatOf(parts[2]);
            var a = parts.Count >= 4 ? FloatOf(parts[3]) : 1f;
            if (r == null || g == null || b == null || a == null) return null;
            return new Color(r.Value, g.Value, b.Value, a.Value);
        }

        /// <summary>A vector from `[x,y,z]`; null when the token is anything else.</summary>
        public static Vector3? Vector3Of(JToken token)
        {
            if (!(ParamReader.Structured(token) is JArray parts) || parts.Count < 3) return null;
            var x = FloatOf(parts[0]);
            var y = FloatOf(parts[1]);
            var z = FloatOf(parts[2]);
            if (x == null || y == null || z == null) return null;
            return new Vector3(x.Value, y.Value, z.Value);
        }
    }
}
