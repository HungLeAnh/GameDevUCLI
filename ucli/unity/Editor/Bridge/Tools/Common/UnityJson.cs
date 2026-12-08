using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Unity objects to and from JSON tokens with <see cref="UnityValueConverter"/>.</summary>
    internal static class UnityJson
    {
        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            Converters = { new UnityValueConverter() },
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
        };

        /// <summary>The serializer for reads and writes of Unity values (vectors, colors, object references).</summary>
        public static readonly JsonSerializer Serializer = JsonSerializer.Create(Settings);

        /// <summary>
        /// A value as a token in the shape the clients read: numbers as `long` / `double` (a float widens, so 0.1f reads as
        /// 0.10000000149011612), Unity types through the converter. Throws when the value cannot be serialised.
        /// </summary>
        public static JToken ToToken(object value) => value == null ? JValue.CreateNull() : Plain(JToken.FromObject(value, Serializer));

        private static JToken Plain(JToken token)
        {
            switch (token)
            {
                case JObject obj:
                    var copy = new JObject();
                    foreach (var property in obj.Properties()) copy[property.Name] = Plain(property.Value);
                    return copy;
                case JArray array:
                    var items = new JArray();
                    foreach (var item in array) items.Add(Plain(item));
                    return items;
                case JValue value when value.Type == JTokenType.Float:
                    return new JValue(Convert.ToDouble(value.Value));
                case JValue value when value.Type == JTokenType.Integer:
                    return new JValue(Convert.ToInt64(value.Value));
                default:
                    return token;
            }
        }
    }
}
