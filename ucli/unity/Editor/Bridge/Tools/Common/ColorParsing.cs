using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>A color from the forms a client sends: `[r,g,b]` / `[r,g,b,a]` (0-1), `{r,g,b,a}`, `#rrggbb[aa]`, or any of these as a JSON string.</summary>
    internal static class ColorParsing
    {
        public static bool TryParse(JToken token, out Color color, out string error)
        {
            color = Color.white;
            error = null;
            if (token == null || token.Type == JTokenType.Null)
            {
                error = "a color is required";
                return false;
            }
            try
            {
                if (token.Type == JTokenType.String)
                {
                    var text = token.ToString().Trim();
                    if (text.StartsWith("[") || text.StartsWith("{")) return TryParse(JToken.Parse(text), out color, out error);
                }
                if (token is JArray array && array.Count != 3 && array.Count != 4)
                {
                    error = "Color array must have 3 or 4 elements.";
                    return false;
                }
                if (token is JArray parts)
                {
                    color = new Color(parts[0].Value<float>(), parts[1].Value<float>(), parts[2].Value<float>(), parts.Count == 4 ? parts[3].Value<float>() : 1f);
                    return true;
                }
                color = token.ToObject<Color>(UnityJson.Serializer);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
