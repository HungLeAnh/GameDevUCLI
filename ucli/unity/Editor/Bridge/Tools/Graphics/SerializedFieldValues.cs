using System;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Serialized fields of pipeline assets and renderer features, read into JSON and written from it. An enum reads as
    /// its name, an object reference as `{name, path}`, a color or vector as a float array; a type with no plain JSON
    /// form reads as the name of its property type.
    /// </summary>
    internal static class SerializedFieldValues
    {
        public static JToken Read(SerializedProperty property)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Boolean:
                    return property.boolValue;
                case SerializedPropertyType.Integer:
                    return property.type == "long" ? property.longValue : property.intValue;
                case SerializedPropertyType.Float:
                    return new JValue(property.floatValue);
                case SerializedPropertyType.String:
                    return property.stringValue;
                case SerializedPropertyType.Enum:
                    var names = property.enumNames;
                    var index = property.enumValueIndex;
                    return index >= 0 && index < names.Length ? (JToken)names[index] : index;
                case SerializedPropertyType.ObjectReference:
                    var target = property.objectReferenceValue;
                    return target == null
                        ? JValue.CreateNull()
                        : new JObject { ["name"] = target.name, ["path"] = AssetDatabase.GetAssetPath(target) };
                case SerializedPropertyType.Color:
                    return GraphicsJson.Of(property.colorValue);
                case SerializedPropertyType.Vector2:
                    return GraphicsJson.Floats(property.vector2Value.x, property.vector2Value.y);
                case SerializedPropertyType.Vector3:
                    return GraphicsJson.Of(property.vector3Value);
                case SerializedPropertyType.LayerMask:
                    return property.intValue;
                default:
                    return property.propertyType.ToString();
            }
        }

        /// <summary>Writes <paramref name="value"/> into the property; false when the value does not fit its type.</summary>
        public static bool TryWrite(SerializedProperty property, JToken value)
        {
            try
            {
                switch (property.propertyType)
                {
                    case SerializedPropertyType.Boolean:
                        var flag = GraphicsJson.BoolOf(value);
                        if (flag == null) return false;
                        property.boolValue = flag.Value;
                        return true;
                    case SerializedPropertyType.Integer:
                    case SerializedPropertyType.LayerMask:
                        var whole = WholeOf(value);
                        if (whole == null) return false;
                        if (property.type == "long") property.longValue = whole.Value;
                        else property.intValue = GraphicsJson.IntOf(value) ?? 0;
                        return true;
                    case SerializedPropertyType.Float:
                        var number = GraphicsJson.FloatOf(value);
                        if (number == null) return false;
                        property.floatValue = number.Value;
                        return true;
                    case SerializedPropertyType.String:
                        property.stringValue = value?.ToString() ?? "";
                        return true;
                    case SerializedPropertyType.Enum:
                        return TryWriteEnum(property, value);
                    case SerializedPropertyType.ObjectReference:
                        return TryWriteReference(property, value);
                    case SerializedPropertyType.Color:
                        var color = GraphicsJson.ColorOf(value);
                        if (color == null) return false;
                        property.colorValue = color.Value;
                        return true;
                    case SerializedPropertyType.Vector2:
                        if (!(ParamReader.Structured(value) is JArray pair) || pair.Count < 2) return false;
                        property.vector2Value = new Vector2(GraphicsJson.FloatOf(pair[0]) ?? 0f, GraphicsJson.FloatOf(pair[1]) ?? 0f);
                        return true;
                    case SerializedPropertyType.Vector3:
                        var vector = GraphicsJson.Vector3Of(value);
                        if (vector == null) return false;
                        property.vector3Value = vector.Value;
                        return true;
                    default:
                        return false;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>A whole number for an integer field: a JSON integer, a JSON number with its fraction dropped, or invariant integer text.</summary>
        private static long? WholeOf(JToken value)
        {
            if (value == null) return null;
            if (value.Type == JTokenType.Integer) return (long)value;
            if (value.Type == JTokenType.Float) return (long)(double)value;
            if (value.Type != JTokenType.String) return null;
            return long.TryParse((string)value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : (long?)null;
        }

        private static bool TryWriteEnum(SerializedProperty property, JToken value)
        {
            if (value == null || value.Type == JTokenType.Null) return false;
            var names = property.enumNames;
            var text = value.ToString();
            for (var i = 0; i < names.Length; i++)
            {
                if (!string.Equals(names[i], text, StringComparison.OrdinalIgnoreCase)) continue;
                property.enumValueIndex = i;
                return true;
            }
            var index = GraphicsJson.IntOf(value);
            if (index == null || index < 0 || index >= names.Length) return false;
            property.enumValueIndex = index.Value;
            return true;
        }

        private static bool TryWriteReference(SerializedProperty property, JToken value)
        {
            if (value == null || value.Type == JTokenType.Null)
            {
                property.objectReferenceValue = null;
                return true;
            }
            var path = value is JObject reference ? reference["path"]?.ToString() : value.ToString();
            if (string.IsNullOrEmpty(path)) return false;
            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            if (asset == null) return false;
            property.objectReferenceValue = asset;
            return true;
        }
    }
}
