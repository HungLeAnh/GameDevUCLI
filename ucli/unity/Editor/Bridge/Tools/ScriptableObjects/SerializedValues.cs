using System;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// A <see cref="SerializedProperty"/> set from a JSON value, by the property's own type: numbers, bools, strings, enums
    /// (by name or index), vectors, colors, rects, bounds, quaternions (euler or xyzw), layer masks, animation curves, object
    /// references, and arrays and structs value by value. Every call answers one message.
    /// </summary>
    internal static class SerializedValues
    {
        public const int MaxDepth = 20;

        /// <summary>Sets the property; false with the reason in <paramref name="message"/> when the value does not fit it.</summary>
        public static bool TrySet(SerializedProperty property, JToken value, out string message) => TrySet(property, value, out message, 0);

        private static bool TrySet(SerializedProperty property, JToken value, out string message, int depth)
        {
            message = null;
            if (depth > MaxDepth)
            {
                message = $"Maximum recursion depth ({MaxDepth}) exceeded. Check for circular references.";
                return false;
            }
            try
            {
                if (property.isArray && property.propertyType != SerializedPropertyType.String) return SetArray(property, value, out message, depth);
                switch (property.propertyType)
                {
                    case SerializedPropertyType.Integer:
                    case SerializedPropertyType.ArraySize:
                        return SetInteger(property, value, out message);
                    case SerializedPropertyType.Boolean:
                        return SetBoolean(property, value, out message);
                    case SerializedPropertyType.Float:
                        return SetFloat(property, value, out message);
                    case SerializedPropertyType.String:
                        property.stringValue = value.Type == JTokenType.Null ? null : value.ToString();
                        message = "Set string.";
                        return true;
                    case SerializedPropertyType.Enum:
                        return SetEnum(property, value, out message);
                    case SerializedPropertyType.ObjectReference:
                        return SetReference(property, value, out message);
                    case SerializedPropertyType.LayerMask:
                        property.intValue = value.Value<int>();
                        message = "Set LayerMask.";
                        return true;
                    case SerializedPropertyType.AnimationCurve:
                        return SetCurve(property, value, out message);
                    case SerializedPropertyType.Quaternion:
                        return SetQuaternion(property, value, out message);
                    case SerializedPropertyType.Generic:
                        return SetStruct(property, value, out message, depth);
                    default:
                        return SetComposite(property, value, out message);
                }
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return false;
            }
        }

        private static bool SetInteger(SerializedProperty property, JToken value, out string message)
        {
            message = "Expected integer value.";
            if (!TryNumber(value, out var number)) return false;
            if (property.type == "long") property.longValue = (long)number;
            else property.intValue = (int)number;
            message = property.type == "long" ? "Set long." : "Set int.";
            return true;
        }

        private static bool SetBoolean(SerializedProperty property, JToken value, out string message)
        {
            message = "Expected boolean value.";
            if (value.Type == JTokenType.Boolean) property.boolValue = (bool)value;
            else if (!bool.TryParse(value.ToString(), out var parsed)) return false;
            else property.boolValue = parsed;
            message = "Set bool.";
            return true;
        }

        private static bool SetFloat(SerializedProperty property, JToken value, out string message)
        {
            message = "Expected float value.";
            if (!TryNumber(value, out var number)) return false;
            if (property.type == "double") property.doubleValue = number;
            else property.floatValue = (float)number;
            message = "Set float.";
            return true;
        }

        private static bool SetEnum(SerializedProperty property, JToken value, out string message)
        {
            message = "Enum has no names.";
            var names = property.enumNames;
            if (names == null || names.Length == 0) return false;
            if (value.Type == JTokenType.Integer)
            {
                var index = (int)value;
                if (index < 0 || index >= names.Length)
                {
                    message = $"Enum index out of range: {index}";
                    return false;
                }
                property.enumValueIndex = index;
                message = "Set enum.";
                return true;
            }
            var text = value.ToString();
            for (var i = 0; i < names.Length; i++)
            {
                if (!string.Equals(names[i], text, StringComparison.OrdinalIgnoreCase)) continue;
                property.enumValueIndex = i;
                message = "Set enum.";
                return true;
            }
            message = $"Unknown enum name '{text}'.";
            return false;
        }

        private static bool SetReference(SerializedProperty property, JToken value, out string message)
        {
            if (!ObjectReferences.TryResolve(value, out var target, out message)) return false;
            property.objectReferenceValue = target;
            message = target == null ? "Cleared reference." : $"Set reference to '{target.name}'.";
            return true;
        }

        private static bool SetCurve(SerializedProperty property, JToken value, out string message)
        {
            message = "AnimationCurve expects an array of keys or {keys:[...]}: each key {time, value, inTangent, outTangent}.";
            var keys = (value as JObject)?["keys"] as JArray ?? value as JArray;
            if (keys == null) return false;
            var curve = new AnimationCurve();
            foreach (var key in keys)
            {
                if (!(key is JObject frame) || frame["time"] == null || frame["value"] == null) return false;
                curve.AddKey(new Keyframe(frame["time"].Value<float>(), frame["value"].Value<float>(), frame["inTangent"]?.Value<float>() ?? 0f, frame["outTangent"]?.Value<float>() ?? 0f));
            }
            property.animationCurveValue = curve;
            message = "Set AnimationCurve.";
            return true;
        }

        private static bool SetQuaternion(SerializedProperty property, JToken value, out string message)
        {
            message = "Expected Quaternion: [x,y,z,w], {x,y,z,w}, or euler angles [x,y,z] / {x,y,z}.";
            if (!TryFloats(value, new[] { "x", "y", "z", "w" }, out var parts) && !TryFloats(value, new[] { "x", "y", "z" }, out parts)) return false;
            property.quaternionValue = parts.Length == 4 ? new Quaternion(parts[0], parts[1], parts[2], parts[3]) : Quaternion.Euler(parts[0], parts[1], parts[2]);
            message = "Set Quaternion.";
            return true;
        }

        private static bool SetStruct(SerializedProperty property, JToken value, out string message, int depth)
        {
            if (!(value is JObject fields))
            {
                message = $"Expected object (JObject) for struct/class property, got {value.Type}.";
                return false;
            }
            var failures = new System.Collections.Generic.List<string>();
            var done = 0;
            foreach (var field in fields.Properties())
            {
                var child = property.FindPropertyRelative(field.Name);
                if (child == null)
                {
                    failures.Add($"Property not found: {property.propertyPath}.{field.Name}");
                    continue;
                }
                if (TrySet(child, field.Value, out var childMessage, depth + 1)) done++;
                else failures.Add($"{field.Name}: {childMessage}");
            }
            message = failures.Count == 0 ? $"Set struct/class with {fields.Count} fields." : $"Set {done}/{fields.Count} fields. Errors: {string.Join("; ", failures)}";
            return done > 0 || failures.Count == 0;
        }

        private static bool SetArray(SerializedProperty property, JToken value, out string message, int depth)
        {
            if (!(value is JArray items))
            {
                message = $"Expected array (JArray) for array property, got {value.Type}.";
                return false;
            }
            property.arraySize = items.Count;
            var failures = new System.Collections.Generic.List<string>();
            var done = 0;
            for (var i = 0; i < items.Count; i++)
            {
                if (TrySet(property.GetArrayElementAtIndex(i), items[i], out var elementMessage, depth + 1)) done++;
                else failures.Add($"[{i}]: {elementMessage}");
            }
            message = failures.Count == 0 ? $"Set array with {items.Count} elements." : $"Set {done}/{items.Count} elements. Errors: {string.Join("; ", failures)}";
            return done > 0 || items.Count == 0;
        }

        private static bool SetComposite(SerializedProperty property, JToken value, out string message)
        {
            message = $"Unsupported SerializedPropertyType: {property.propertyType}.";
            switch (property.propertyType)
            {
                case SerializedPropertyType.Vector2:
                    if (!TryFloats(value, new[] { "x", "y" }, out var v2)) return Expected(out message, "Vector2 (array or object)");
                    property.vector2Value = new Vector2(v2[0], v2[1]);
                    break;
                case SerializedPropertyType.Vector3:
                    if (!TryFloats(value, new[] { "x", "y", "z" }, out var v3)) return Expected(out message, "Vector3 (array or object)");
                    property.vector3Value = new Vector3(v3[0], v3[1], v3[2]);
                    break;
                case SerializedPropertyType.Vector4:
                    if (!TryFloats(value, new[] { "x", "y", "z", "w" }, out var v4)) return Expected(out message, "Vector4 (array or object)");
                    property.vector4Value = new Vector4(v4[0], v4[1], v4[2], v4[3]);
                    break;
                case SerializedPropertyType.Vector2Int:
                    if (!TryFloats(value, new[] { "x", "y" }, out var i2)) return Expected(out message, "Vector2Int (array or object)");
                    property.vector2IntValue = new Vector2Int((int)i2[0], (int)i2[1]);
                    break;
                case SerializedPropertyType.Vector3Int:
                    if (!TryFloats(value, new[] { "x", "y", "z" }, out var i3)) return Expected(out message, "Vector3Int (array or object)");
                    property.vector3IntValue = new Vector3Int((int)i3[0], (int)i3[1], (int)i3[2]);
                    break;
                case SerializedPropertyType.Rect:
                    if (!TryFloats(value, new[] { "x", "y", "width", "height" }, out var rect)) return Expected(out message, "Rect ([x,y,width,height] or object)");
                    property.rectValue = new Rect(rect[0], rect[1], rect[2], rect[3]);
                    break;
                case SerializedPropertyType.Color:
                    if (!ColorParsing.TryParse(value, out var color, out _)) return Expected(out message, "Color (array or object)");
                    property.colorValue = color;
                    break;
                case SerializedPropertyType.Bounds:
                    if (!(value is JObject bounds) || !TryFloats(bounds["center"], new[] { "x", "y", "z" }, out var centre) || !TryFloats(bounds["size"], new[] { "x", "y", "z" }, out var size)) return Expected(out message, "Bounds ({center, size})");
                    property.boundsValue = new Bounds(new Vector3(centre[0], centre[1], centre[2]), new Vector3(size[0], size[1], size[2]));
                    break;
                default:
                    return false;
            }
            message = $"Set {property.propertyType}.";
            return true;
        }

        private static bool Expected(out string message, string what)
        {
            message = $"Expected {what}.";
            return false;
        }

        private static bool TryNumber(JToken value, out double number)
        {
            number = 0;
            if (value.Type == JTokenType.Integer || value.Type == JTokenType.Float)
            {
                number = value.Value<double>();
                return true;
            }
            return double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        }

        private static bool TryFloats(JToken token, string[] names, out float[] parts)
        {
            parts = new float[names.Length];
            if (token is JArray array)
            {
                if (array.Count != names.Length) return false;
                for (var i = 0; i < names.Length; i++)
                {
                    if (!TryNumber(array[i], out var number)) return false;
                    parts[i] = (float)number;
                }
                return true;
            }
            if (!(token is JObject obj)) return false;
            for (var i = 0; i < names.Length; i++)
            {
                if (obj[names[i]] == null || !TryNumber(obj[names[i]], out var number)) return false;
                parts[i] = (float)number;
            }
            return true;
        }
    }
}
