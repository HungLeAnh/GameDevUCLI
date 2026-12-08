using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `gfx` param reads; the reply values they pair with are <see cref="JsonValues"/>.</summary>
    internal static class GraphicsJson
    {
        /// <summary>A float from a JSON number or numeric text; null when absent or neither.</summary>
        public static float? FloatOf(JToken token) => ParamReader.FloatValue(token);

        /// <summary>The key's float under any of its spellings (see <see cref="ParamReader.Token"/>).</summary>
        public static float? FloatOf(JObject parameters, string key) => FloatOf(ParamReader.Token(parameters, key));

        /// <summary>A bool from JSON true/false, "true"/"false", "1"/"0", "yes"/"no", "on"/"off" or a number; null otherwise.</summary>
        public static bool? BoolOf(JToken token) => ParamReader.LenientBoolValue(token);

        /// <summary>An int from a JSON number (a fraction is dropped) or numeric text; null when absent or neither.</summary>
        public static int? IntOf(JToken token) => ParamReader.IntValue(token, IntFraction.Truncate);

        /// <summary>An enum value by name (any case) or by number; false when it is neither.</summary>
        public static bool TryEnum<T>(JToken token, out T value) where T : struct => ParamReader.TryEnumValue(token, out value);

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
