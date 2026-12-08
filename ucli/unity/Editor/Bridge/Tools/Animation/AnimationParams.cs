using System.Globalization;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The numbers the `anim` commands read from params and print in replies. A value that is given but is not what the key
    /// needs throws (see <see cref="ParamReader.RequireFloat"/>), which the bridge answers as a tool error naming the key.
    /// </summary>
    internal static class AnimationParams
    {
        /// <summary>The key's value as a float, under any spelling of the key; null when absent or null.</summary>
        public static float? Float(JObject parameters, string key)
        {
            var token = ParamReader.Token(parameters, key);
            return token == null ? (float?)null : ParamReader.RequireFloat(token, key);
        }

        /// <summary>A float as the replies' messages print it: invariant culture, no trailing zeros (`0.1`, `1`).</summary>
        public static string Num(float value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
