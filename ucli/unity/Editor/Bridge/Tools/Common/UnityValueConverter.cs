using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// How Unity value types read and write as JSON for the editing tools. Writing: vectors, quaternions, colors, rects and
    /// bounds as flat objects, a matrix as its 16 elements, a UnityEngine.Object as its asset path (an asset) or
    /// `{name, instanceID}` (a scene object). Reading accepts arrays as well as objects (`[x,y,z]`), and a color a `#rrggbb` string.
    /// </summary>
    internal sealed class UnityValueConverter : JsonConverter
    {
        public override bool CanConvert(Type type) =>
            type == typeof(Vector3) || type == typeof(Vector2) || type == typeof(Quaternion) || type == typeof(Color)
            || type == typeof(Rect) || type == typeof(Bounds) || type == typeof(Matrix4x4) || typeof(UnityEngine.Object).IsAssignableFrom(type);

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            switch (value)
            {
                case null:
                    writer.WriteNull();
                    break;
                case Vector3 v:
                    WriteFloats(writer, ("x", v.x), ("y", v.y), ("z", v.z));
                    break;
                case Vector2 v:
                    WriteFloats(writer, ("x", v.x), ("y", v.y));
                    break;
                case Quaternion q:
                    WriteFloats(writer, ("x", q.x), ("y", q.y), ("z", q.z), ("w", q.w));
                    break;
                case Color c:
                    WriteFloats(writer, ("r", c.r), ("g", c.g), ("b", c.b), ("a", c.a));
                    break;
                case Rect r:
                    WriteFloats(writer, ("x", r.x), ("y", r.y), ("width", r.width), ("height", r.height));
                    break;
                case Bounds b:
                    writer.WriteStartObject();
                    writer.WritePropertyName("center");
                    serializer.Serialize(writer, b.center);
                    writer.WritePropertyName("size");
                    serializer.Serialize(writer, b.size);
                    writer.WriteEndObject();
                    break;
                case Matrix4x4 m:
                    WriteMatrix(writer, m);
                    break;
                case UnityEngine.Object obj:
                    WriteObject(writer, obj);
                    break;
                default:
                    throw new JsonSerializationException($"UnityValueConverter cannot write {value.GetType()}");
            }
        }

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return objectType.IsValueType ? Activator.CreateInstance(objectType) : null;
            var token = JToken.Load(reader);
            if (objectType == typeof(Vector3)) return new Vector3(Part(token, 0, "x"), Part(token, 1, "y"), Part(token, 2, "z"));
            if (objectType == typeof(Vector2)) return new Vector2(Part(token, 0, "x"), Part(token, 1, "y"));
            if (objectType == typeof(Quaternion)) return new Quaternion(Part(token, 0, "x"), Part(token, 1, "y"), Part(token, 2, "z"), Part(token, 3, "w"));
            if (objectType == typeof(Color)) return ReadColor(token);
            if (objectType == typeof(Rect)) return new Rect(Part(token, 0, "x"), Part(token, 1, "y"), Part(token, 2, "width"), Part(token, 3, "height"));
            if (objectType == typeof(Bounds))
            {
                var center = token["center"].ToObject<Vector3>(serializer);
                var size = token["size"].ToObject<Vector3>(serializer);
                return new Bounds(center, size);
            }
            throw new JsonSerializationException($"Cannot read a {objectType.Name} from {token.ToString(Formatting.None)}.");
        }

        private static void WriteFloats(JsonWriter writer, params (string name, float value)[] parts)
        {
            writer.WriteStartObject();
            foreach (var (name, value) in parts)
            {
                writer.WritePropertyName(name);
                writer.WriteValue(value);
            }
            writer.WriteEndObject();
        }

        private static void WriteMatrix(JsonWriter writer, Matrix4x4 m)
        {
            writer.WriteStartObject();
            for (var row = 0; row < 4; row++)
            {
                for (var column = 0; column < 4; column++)
                {
                    writer.WritePropertyName($"m{row}{column}");
                    writer.WriteValue(m[row, column]);
                }
            }
            writer.WriteEndObject();
        }

        private static void WriteObject(JsonWriter writer, UnityEngine.Object obj)
        {
            if (obj == null)
            {
                writer.WriteNull();
                return;
            }
            var isAsset = AssetDatabase.Contains(obj);
            var path = isAsset ? AssetDatabase.GetAssetPath(obj) : null;
            if (!string.IsNullOrEmpty(path))
            {
                writer.WriteValue(path);
                return;
            }
            writer.WriteStartObject();
            writer.WritePropertyName("name");
            writer.WriteValue(obj.name);
            writer.WritePropertyName("instanceID");
            writer.WriteValue(ObjectIds.Of(obj));
            if (isAsset)
            {
                writer.WritePropertyName("isAssetWithoutPath");
                writer.WriteValue(true);
            }
            writer.WriteEndObject();
        }

        private static float Part(JToken token, int index, string name)
        {
            var part = token is JArray array ? (index < array.Count ? array[index] : null) : token[name];
            if (part == null) throw new JsonSerializationException($"Missing '{name}' in {token.ToString(Formatting.None)}.");
            return part.Value<float>();
        }

        private static Color ReadColor(JToken token)
        {
            if (token.Type == JTokenType.String)
            {
                var text = token.ToString();
                if (ColorUtility.TryParseHtmlString(text, out var parsed)) return parsed;
                throw new JsonSerializationException($"'{text}' is not a color (use #rrggbb, #rrggbbaa or a name).");
            }
            if (token is JArray array)
            {
                if (array.Count < 3) throw new JsonSerializationException($"A color needs 3 or 4 numbers, got {token.ToString(Formatting.None)}.");
                return new Color(array[0].Value<float>(), array[1].Value<float>(), array[2].Value<float>(), array.Count > 3 ? array[3].Value<float>() : 1f);
            }
            return new Color(token["r"].Value<float>(), token["g"].Value<float>(), token["b"].Value<float>(), token["a"]?.Value<float>() ?? 1f);
        }
    }
}
