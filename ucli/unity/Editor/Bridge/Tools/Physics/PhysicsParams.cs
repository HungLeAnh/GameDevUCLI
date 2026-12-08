using System;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Reads shared by the `phys` handlers: the dimension, float vectors, a target and the layer-mask text.</summary>
    internal static class PhysicsParams
    {
        public const string Dim3D = "3d";
        public const string Dim2D = "2d";

        /// <summary>The `dimension` param lower-cased; <paramref name="fallback"/> when it is absent.</summary>
        public static string Dimension(JObject p, string fallback = Dim3D) =>
            (ParamReader.TextOf(p, "dimension") ?? fallback).ToLowerInvariant();

        public static string InvalidDimension(string dimension) => $"Invalid dimension: '{dimension}'. Use '3d' or '2d'.";

        /// <summary>The param as a float; null when absent or not a number.</summary>
        public static float? Float(JObject p, string key) => TryFloat(ParamReader.Token(p, key), out var value) ? value : (float?)null;

        public static bool TryFloat(JToken token, out float value)
        {
            value = 0f;
            if (token == null || token.Type == JTokenType.Null) return false;
            if (token.Type == JTokenType.Float || token.Type == JTokenType.Integer)
            {
                value = (float)Convert.ToDouble(((JValue)token).Value, CultureInfo.InvariantCulture);
                return true;
            }
            return float.TryParse(token.ToString().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>
        /// The numbers of a JSON array (given as such or as JSON text); null when the token is not an array or an item is not a
        /// number.
        /// </summary>
        public static float[] Components(JToken token)
        {
            if (!(ParamReader.Structured(token) is JArray array)) return null;
            var values = new float[array.Count];
            for (var i = 0; i < array.Count; i++)
            {
                if (!TryFloat(array[i], out values[i])) return null;
            }
            return values;
        }

        public static float[] Components(JObject p, string key) => Components(ParamReader.Token(p, key));

        /// <summary>The first <paramref name="count"/> components of a param; an error text when it is missing or too short.</summary>
        public static bool TryVector(JObject p, string key, int count, string missing, string tooShort, out float[] vector, out string error)
        {
            vector = Components(p, key);
            error = null;
            if (vector == null) error = missing;
            else if (vector.Length < count) error = tooShort;
            return error == null;
        }

        public static Vector3 ToVector3(float[] v) => new Vector3(v[0], v[1], v[2]);

        public static Vector2 ToVector2(float[] v) => new Vector2(v[0], v[1]);

        /// <summary>A JSON array of floats, each a float on the wire (0.01f reads 0.01, never 0.009999999776).</summary>
        public static JArray Vec(params float[] values)
        {
            var array = new JArray();
            foreach (var value in values) array.Add(new JValue(value));
            return array;
        }

        public static JArray Vec(Vector3 v) => Vec(v.x, v.y, v.z);

        public static JArray Vec(Vector2 v) => Vec(v.x, v.y);

        public static JArray Vec(Quaternion q) => Vec(q.x, q.y, q.z, q.w);

        /// <summary>The GameObject a `target` names (instance id, path or name; `search_method` forces one way).</summary>
        public static GameObject FindTarget(JObject p, string key = "target") =>
            TargetResolver.FindTarget(ParamReader.TextOf(p, key), ParamReader.TextOf(p, "search_method"));

        /// <summary>A layer mask from a number or a layer name; every layer when absent. Throws for an unknown name.</summary>
        public static int Mask(JObject p)
        {
            var text = ParamReader.TextOf(p, "layer_mask");
            if (string.IsNullOrEmpty(text)) return ~0;
            if (int.TryParse(text, out var mask)) return mask;
            var layer = UnityEngine.LayerMask.NameToLayer(text);
            if (layer >= 0) return 1 << layer;
            throw new ArgumentException($"Unknown layer name: '{text}'. Use a valid layer name or integer mask.");
        }
    }
}
