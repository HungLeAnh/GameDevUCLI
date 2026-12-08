using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Sets members of a component (or any object) from a JSON map `{ "field": value }`. A member is a public or
    /// [SerializeField] field or a writable property, found case-insensitively; a value is converted to the member's
    /// type (numbers from strings, enums by name, vectors and colors from arrays, Unity objects from an asset path or
    /// instance id); an object value reaches into a nested class or struct. An unknown name falls back to the object's
    /// serialized property of that name (`m_Intensity`).
    /// </summary>
    internal static class PropertyWriter
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        /// <summary>Sets every entry of <paramref name="map"/> on <paramref name="target"/>; returns one error per entry that failed.</summary>
        public static List<string> Apply(object target, JObject map)
        {
            var errors = new List<string>();
            foreach (var entry in map.Properties())
            {
                if (!TrySet(target, entry.Name, entry.Value, out var error)) errors.Add(error);
            }
            return errors;
        }

        public static bool TrySet(object target, string name, JToken value, out string error)
        {
            error = null;
            if (target == null || string.IsNullOrEmpty(name))
            {
                error = "Invalid component or property name";
                return false;
            }
            try
            {
                var member = FindMember(target.GetType(), name, value is JObject);
                if (member == null) return TrySetSerialized(target, name, value, out error);
                var memberType = TypeOf(member);
                var current = value is JObject && !IsLeaf(memberType) ? ValueOf(member, target) : null;
                var converted = Convert(value, memberType, current);
                Write(member, target, converted);
                return true;
            }
            catch (Exception ex)
            {
                error = $"Could not set '{name}' on {target.GetType().Name}: {(ex is TargetInvocationException inner && inner.InnerException != null ? inner.InnerException.Message : ex.Message)}";
                return false;
            }
        }

        private static MemberInfo FindMember(Type type, string name, bool reachInto)
        {
            MemberInfo ignoreCase = null;
            for (var current = type; current != null && current != typeof(object); current = current.BaseType)
            {
                foreach (var member in current.GetMembers(Members))
                {
                    if (!IsSettable(member, reachInto)) continue;
                    if (member.Name == name) return member;
                    if (ignoreCase == null && string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase)) ignoreCase = member;
                }
            }
            return ignoreCase;
        }

        /// <param name="reachInto">A get-only property counts too: a nested object value sets members of what it returns.</param>
        private static bool IsSettable(MemberInfo member, bool reachInto)
        {
            switch (member)
            {
                case FieldInfo field:
                    return !field.IsInitOnly && !field.IsStatic && !field.Name.EndsWith("k__BackingField")
                           && (field.IsPublic || field.IsDefined(typeof(SerializeField), true));
                case PropertyInfo property:
                    if (property.GetIndexParameters().Length > 0) return false;
                    if (property.CanWrite && property.SetMethod.IsPublic && !property.SetMethod.IsStatic) return true;
                    return reachInto && property.CanRead && property.GetMethod.IsPublic && !property.GetMethod.IsStatic;
                default:
                    return false;
            }
        }

        private static Type TypeOf(MemberInfo member) => member is FieldInfo field ? field.FieldType : ((PropertyInfo)member).PropertyType;

        private static object ValueOf(MemberInfo member, object target) =>
            member is FieldInfo field ? field.GetValue(target) : ((PropertyInfo)member).GetValue(target);

        private static void Write(MemberInfo member, object target, object value)
        {
            if (member is FieldInfo field)
            {
                field.SetValue(target, value);
                return;
            }
            var property = (PropertyInfo)member;
            if (property.CanWrite) property.SetValue(target, value);
        }

        /// <summary>Types a JSON value converts to as a whole (not by reaching into their members).</summary>
        private static bool IsLeaf(Type type) =>
            type.IsPrimitive || type == typeof(string) || type.IsEnum || type == typeof(decimal)
            || typeof(UnityEngine.Object).IsAssignableFrom(type) || typeof(IEnumerable).IsAssignableFrom(type)
            || type == typeof(Vector2) || type == typeof(Vector3) || type == typeof(Vector4) || type == typeof(Quaternion)
            || type == typeof(Color) || type == typeof(Color32) || type == typeof(Rect) || type == typeof(Bounds) || type == typeof(LayerMask);

        private static object Convert(JToken value, Type type, object current)
        {
            if (value == null || value.Type == JTokenType.Null)
            {
                if (type.IsValueType && Nullable.GetUnderlyingType(type) == null) throw new ArgumentException($"null is not a {type.Name}");
                return null;
            }
            if (typeof(UnityEngine.Object).IsAssignableFrom(type)) return ResolveObject(value, type);
            if (type.IsEnum) return ParseEnum(value, type);
            if (type == typeof(string)) return value.Type == JTokenType.String ? value.ToString() : value.ToString(Formatting.None);
            if (type == typeof(Vector4)) return ReadVector4(value);
            if (type == typeof(Color32)) return (Color32)value.ToObject<Color>(UnityJson.Serializer);
            if (type == typeof(LayerMask)) return (LayerMask)LayerBits(value);
            if (value is JObject map && !IsLeaf(type) && !type.IsGenericType)
            {
                var target = current ?? Activator.CreateInstance(type);
                var errors = Apply(target, map);
                if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors));
                return target;
            }
            return value.ToObject(type, UnityJson.Serializer);
        }

        private static object ParseEnum(JToken value, Type type)
        {
            if (value.Type == JTokenType.Integer) return Enum.ToObject(type, (long)value);
            var text = value.ToString().Trim();
            if (long.TryParse(text, out var number)) return Enum.ToObject(type, number);
            try
            {
                return Enum.Parse(type, text, true);
            }
            catch (ArgumentException)
            {
                throw new ArgumentException($"'{text}' is not a {type.Name} ({string.Join("|", Enum.GetNames(type))})");
            }
        }

        private static Vector4 ReadVector4(JToken value)
        {
            JToken[] parts = null;
            if (value is JArray array && array.Count == 4) parts = new[] { array[0], array[1], array[2], array[3] };
            else if (value is JObject obj) parts = new[] { obj["x"], obj["y"], obj["z"], obj["w"] };
            if (parts == null) throw new ArgumentException($"{value.ToString(Formatting.None)} is not a Vector4 ([x,y,z,w])");
            var vector = new Vector4();
            for (var axis = 0; axis < 4; axis++) vector[axis] = parts[axis].Value<float>();
            return vector;
        }

        private static int LayerBits(JToken value)
        {
            if (value.Type == JTokenType.Integer) return (int)value;
            var names = value is JArray array ? array.Select(t => t.ToString()) : value.ToString().Split(',').Select(s => s.Trim());
            var mask = 0;
            foreach (var name in names)
            {
                var layer = LayerMask.NameToLayer(name);
                if (layer < 0) throw new ArgumentException($"no layer named '{name}'");
                mask |= 1 << layer;
            }
            return mask;
        }

        /// <summary>An asset by its path, a scene object by its instance id (a number or `{"instanceID": n}`), or null.</summary>
        private static UnityEngine.Object ResolveObject(JToken value, Type type)
        {
            if (value is JObject obj && obj["instanceID"] != null) value = obj["instanceID"];
            if (value.Type == JTokenType.Integer)
            {
                var byId = ObjectIds.Resolve((int)value);
                if (byId == null) throw new ArgumentException($"no object with instance id {value}");
                return Match(byId, type, value.ToString());
            }
            var text = value.ToString().Trim();
            if (text.Length == 0) return null;
            if (AssetPaths.TryNormalize(text, out var path))
            {
                var asset = AssetDatabase.LoadAssetAtPath(path, type);
                if (asset != null) return asset;
            }
            var go = TargetResolver.FindTarget(text, null);
            if (go != null) return Match(go, type, text);
            throw new ArgumentException($"no {type.Name} at asset path or in the scene named '{text}'");
        }

        private static UnityEngine.Object Match(UnityEngine.Object found, Type type, string label)
        {
            if (type.IsInstanceOfType(found)) return found;
            if (found is GameObject go && typeof(Component).IsAssignableFrom(type))
            {
                var component = go.GetComponent(type);
                if (component != null) return component;
            }
            throw new ArgumentException($"'{label}' is a {found.GetType().Name}, not a {type.Name}");
        }

        /// <summary>The fallback for a name that is no member: the object's serialized property of that name.</summary>
        private static bool TrySetSerialized(object target, string name, JToken value, out string error)
        {
            error = null;
            if (target is UnityEngine.Object unityObject)
            {
                using (var serialized = new SerializedObject(unityObject))
                {
                    var property = serialized.FindProperty(name) ?? serialized.FindProperty("m_" + char.ToUpperInvariant(name[0]) + name.Substring(1));
                    if (property != null && WriteSerialized(property, value))
                    {
                        serialized.ApplyModifiedProperties();
                        return true;
                    }
                }
            }
            error = $"Property '{name}' not found on {target.GetType().Name}.";
            return false;
        }

        private static bool WriteSerialized(SerializedProperty property, JToken value)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                    property.longValue = value.Value<long>();
                    return true;
                case SerializedPropertyType.Boolean:
                    property.boolValue = value.Value<bool>();
                    return true;
                case SerializedPropertyType.Float:
                    property.doubleValue = value.Value<double>();
                    return true;
                case SerializedPropertyType.String:
                    property.stringValue = value.ToString();
                    return true;
                case SerializedPropertyType.Enum:
                    var index = value.Type == JTokenType.Integer ? (int)value : Array.FindIndex(property.enumNames, n => string.Equals(n, value.ToString(), StringComparison.OrdinalIgnoreCase));
                    if (index < 0) return false;
                    property.enumValueIndex = index;
                    return true;
                case SerializedPropertyType.Color:
                    property.colorValue = value.ToObject<Color>(UnityJson.Serializer);
                    return true;
                case SerializedPropertyType.Vector3:
                    property.vector3Value = value.ToObject<Vector3>(UnityJson.Serializer);
                    return true;
                case SerializedPropertyType.Vector2:
                    property.vector2Value = value.ToObject<Vector2>(UnityJson.Serializer);
                    return true;
                default:
                    return false;
            }
        }
    }
}
