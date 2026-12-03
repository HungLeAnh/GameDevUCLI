using Newtonsoft.Json.Linq;

namespace Ucli.Editor
{
    /// <summary>Reads the params every ucli tool shares; a null params object reads as empty.</summary>
    public static class UcliToolArgs
    {
        public const int DefaultLimit = 200;

        public static JObject Normalize(JObject parameters) => parameters ?? new JObject();

        /// <summary>The lower-cased `action`, or `defaultAction` when it is absent.</summary>
        public static string Action(JObject parameters, string defaultAction = "")
        {
            return (parameters?["action"]?.ToString() ?? defaultAction).ToLowerInvariant();
        }

        public static int Limit(JObject parameters) => parameters?["limit"]?.Value<int>() ?? DefaultLimit;

        public static string UnknownAction(string action, string valid) => $"unknown action '{action}' ({valid})";
    }
}
