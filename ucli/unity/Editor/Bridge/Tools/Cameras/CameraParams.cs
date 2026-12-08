using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Where the `cam` commands read their settings: the top-level key the command line sends, or the same key inside a
    /// `properties` object (how a caller that builds the request by hand groups them).
    /// </summary>
    internal static class CameraParams
    {
        /// <summary>The `properties` object, given as such or as JSON text; null when there is none.</summary>
        public static JObject Properties(JObject parameters) => ParamReader.Structured(parameters, "properties") as JObject;

        /// <summary>The key (top level first, then `properties`) under any spelling; null when not given.</summary>
        public static JToken Token(JObject parameters, string key)
        {
            var top = ParamReader.Token(parameters, key);
            if (top != null) return top;
            var properties = Properties(parameters);
            return properties == null ? null : ParamReader.Token(properties, key);
        }

        public static string Text(JObject parameters, string key) => Token(parameters, key)?.ToString();

        public static float? Float(JObject parameters, string key)
        {
            var token = Token(parameters, key);
            return token == null ? (float?)null : ParamReader.RequireFloat(token, key);
        }

        public static int? Int(JObject parameters, string key)
        {
            var token = Token(parameters, key);
            return token == null ? (int?)null : ParamReader.RequireInt(token, key);
        }

        public static bool? Flag(JObject parameters, string key)
        {
            var token = Token(parameters, key);
            return token == null ? (bool?)null : ParamReader.RequireBool(token, key);
        }
    }
}
