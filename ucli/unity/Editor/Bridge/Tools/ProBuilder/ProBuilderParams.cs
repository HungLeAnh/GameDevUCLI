using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// A pb request's values. Each is read from `properties` (an object, or one sent as a JSON string) first, then from
    /// the top level, under either spelling (`faceIndices` / `face_indices`); with several aliases the first present one
    /// wins. Absent values read as the given fallback; values of the wrong kind throw a <see cref="ProBuilderError"/>
    /// naming the key.
    /// </summary>
    internal sealed class ProBuilderParams
    {
        private readonly JObject _request;
        private readonly JObject _properties;

        public ProBuilderParams(JObject request)
        {
            _request = request ?? new JObject();
            _properties = ParamReader.Structured(_request, "properties") as JObject;
        }

        /// <summary>The GameObject a mesh command edits (top-level `target`).</summary>
        public string Target => ParamReader.Text(_request, "target");

        /// <summary>How <see cref="Target"/> is searched (top-level `searchMethod`); null for the default order.</summary>
        public string SearchMethod => ParamReader.Text(_request, "searchMethod");

        /// <summary>The first present value among <paramref name="keys"/>; null when none is given.</summary>
        public JToken Get(params string[] keys)
        {
            foreach (var source in new[] { _properties, _request })
            {
                if (source == null) continue;
                foreach (var key in keys)
                {
                    var token = ParamReader.Token(source, key);
                    if (token != null) return token;
                }
            }
            return null;
        }

        public bool Has(params string[] keys) => Get(keys) != null;

        public string Text(params string[] keys) => Get(keys)?.ToString();

        public float Float(float fallback, params string[] keys) => Number(keys, fallback, token => token.Value<float>());

        public int Int(int fallback, params string[] keys) => Number(keys, fallback, token => token.Value<int>());

        public bool Bool(bool fallback, params string[] keys)
        {
            var token = Get(keys);
            if (token == null) return fallback;
            if (token.Type == JTokenType.Boolean) return (bool)token;
            if (bool.TryParse(token.ToString(), out var value)) return value;
            throw new ProBuilderError($"{keys[0]} must be true or false, not {Show(token)}.");
        }

        /// <summary>A list of integers (a JSON array, or one sent as text); null when absent.</summary>
        public int[] Ints(params string[] keys)
        {
            var token = ParamReader.Structured(Get(keys));
            if (token == null) return null;
            if (token is JArray array && array.All(IsInteger)) return array.Select(item => item.Value<int>()).ToArray();
            throw new ProBuilderError($"{keys[0]} must be a list of integers, not {Show(token)}.");
        }

        /// <summary>A list of numbers (a JSON array, or one sent as text); null when absent.</summary>
        public float[] Floats(params string[] keys)
        {
            var token = ParamReader.Structured(Get(keys));
            if (token == null) return null;
            if (token is JArray array && array.Count > 0 && array.All(IsNumber)) return array.Select(item => item.Value<float>()).ToArray();
            throw new ProBuilderError($"{keys[0]} must be a list of numbers, not {Show(token)}.");
        }

        /// <summary>A list of strings (a JSON array or comma-separated text); null when absent.</summary>
        public string[] Strings(params string[] keys)
        {
            var token = ParamReader.Structured(Get(keys));
            if (token == null) return null;
            if (token is JArray array) return array.Select(item => item.ToString()).ToArray();
            return token.ToString().Split(',').Select(part => part.Trim()).Where(part => part.Length > 0).ToArray();
        }

        /// <summary>`[x,y,z]`, `{x,y,z}` or `"x,y,z"`; null when absent.</summary>
        public Vector3? Vector(params string[] keys)
        {
            var token = ParamReader.Structured(Get(keys));
            if (!ParamReader.TryVector3(token, out var vector, out var error)) throw new ProBuilderError($"{keys[0]}: {error}");
            return vector;
        }

        /// <summary>An edge given as `[a, b]` or `{"a": a, "b": b}` (two vertex indexes).</summary>
        public static (int a, int b) EdgePair(JToken token, string key)
        {
            token = ParamReader.Structured(token);
            if (token is JArray array && array.Count == 2 && array.All(IsInteger)) return (array[0].Value<int>(), array[1].Value<int>());
            if (token is JObject pair && IsInteger(pair["a"]) && IsInteger(pair["b"])) return (pair["a"].Value<int>(), pair["b"].Value<int>());
            throw new ProBuilderError($"{key} must be an edge as [a, b] or {{\"a\": a, \"b\": b}}, not {Show(token)}.");
        }

        private T Number<T>(string[] keys, T fallback, System.Func<JToken, T> read)
        {
            var token = Get(keys);
            if (token == null) return fallback;
            if (IsNumber(token) || (token.Type == JTokenType.String && double.TryParse(token.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
            {
                try
                {
                    return read(token);
                }
                catch (System.Exception)
                {
                    // falls through to the error below (e.g. 1.5 for an integer)
                }
            }
            throw new ProBuilderError($"{keys[0]} must be a number, not {Show(token)}.");
        }

        private static bool IsInteger(JToken token) => token != null && token.Type == JTokenType.Integer;

        private static bool IsNumber(JToken token) => token != null && (token.Type == JTokenType.Integer || token.Type == JTokenType.Float);

        private static string Show(JToken token) => token == null ? "nothing" : token.ToString(Newtonsoft.Json.Formatting.None);
    }
}
