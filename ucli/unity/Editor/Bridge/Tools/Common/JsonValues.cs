using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// JSON values in the shape replies carry. A float stays a float (written with its shortest round-trip digits, 0.212
    /// rather than 0.21199999749660492), an enum is its name, a color is `[r,g,b,a]`.
    /// </summary>
    internal static class JsonValues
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
    }
}
