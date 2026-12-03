using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace Ucli
{
    /// <summary>Text views of objects: one value on one line (FormatValue), or all members as `name: value` lines (Dump).</summary>
    public static class UcliDump
    {
        private const int MaxStringLength = 120;
        private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        // Reading these on a UnityEngine type instantiates a copy (and logs in Edit mode), so a dump skips them.
        private static readonly HashSet<string> InstantiatingProperties = new HashSet<string> { "material", "materials", "mesh" };

        /// <summary>
        /// Members of `target`, one `name: value` per line, nested members indented. Non-public fields start with `-`.
        /// `depth` 1 lists only the target's own members; deeper levels expand nested objects. A Type target dumps its statics.
        /// </summary>
        public static string Dump(object target, int depth, int maxItems)
        {
            if (UcliValues.IsNullOrDestroyed(target)) return "null";
            var writer = new Writer(Math.Max(maxItems, 1));
            if (target is Type staticType) writer.WriteStatics(staticType);
            else writer.WriteInstance(target, Math.Max(depth, 1));
            return writer.ToString();
        }

        /// <summary>One value on one line: `Name (Type)` for Unity objects, `(x,y,z)` for vectors, `[a, b, … +N more]` for collections.</summary>
        public static string FormatValue(object value, int maxItems = 8)
        {
            if (UcliValues.IsNullOrDestroyed(value)) return "null";
            switch (value)
            {
                case string text: return Clip(text);
                case bool flag: return flag ? "true" : "false";
                case float number: return number.ToString("0.######", CultureInfo.InvariantCulture);
                case double number: return number.ToString("0.######", CultureInfo.InvariantCulture);
                case Enum named: return named.ToString();
                case Type type: return type.FullName ?? type.Name;
                case UnityEngine.Object unityObject: return $"{unityObject.name} ({unityObject.GetType().Name})";
                case Vector2 v: return FormatTuple(v.x, v.y);
                case Vector3 v: return FormatTuple(v.x, v.y, v.z);
                case Vector4 v: return FormatTuple(v.x, v.y, v.z, v.w);
                case Quaternion q: return FormatTuple(q.x, q.y, q.z, q.w);
                case Color c: return FormatTuple(c.r, c.g, c.b, c.a);
                case Vector2Int v: return FormatTuple(v.x, v.y);
                case Vector3Int v: return FormatTuple(v.x, v.y, v.z);
                case IConvertible convertible: return convertible.ToString(CultureInfo.InvariantCulture);
                case IEnumerable items: return FormatItems(items, maxItems);
                default: return value.ToString();
            }
        }

        private static string FormatTuple(params float[] parts)
        {
            return "(" + string.Join(",", parts.Select(p => p.ToString("0.######", CultureInfo.InvariantCulture))) + ")";
        }

        private static string Clip(string text)
        {
            var flat = text.Replace("\r", "").Replace("\n", "\\n");
            return flat.Length <= MaxStringLength ? flat : flat.Substring(0, MaxStringLength) + "…";
        }

        private static string FormatItems(IEnumerable items, int maxItems)
        {
            var shown = new List<string>();
            var hasMore = false;
            foreach (var item in items)
            {
                if (shown.Count == maxItems) { hasMore = true; break; }
                shown.Add(FormatValue(item, maxItems));
            }
            if (hasMore)
                shown.Add(items is ICollection collection ? $"… +{collection.Count - maxItems} more" : "…");
            return "[" + string.Join(", ", shown) + "]";
        }

        private static string TypeName(Type type)
        {
            if (!type.IsGenericType) return type.Name;
            var name = type.Name.Substring(0, type.Name.IndexOf('`'));
            return name + "<" + string.Join(", ", type.GetGenericArguments().Select(TypeName)) + ">";
        }

        /// <summary>Leaf values print inline; everything else is a nested object or collection.</summary>
        private static bool IsLeaf(object value)
        {
            if (UcliValues.IsNullOrDestroyed(value)) return true;
            var type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || value is string || value is Type || value is Delegate || value is UnityEngine.Object) return true;
            return type.IsValueType && (type.Namespace == "System" || type.Namespace == "UnityEngine");
        }

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public new bool Equals(object x, object y) => ReferenceEquals(x, y);

            public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }

        private sealed class Writer
        {
            private readonly StringBuilder _text = new StringBuilder();
            private readonly HashSet<object> _onPath = new HashSet<object>(new ReferenceComparer());
            private readonly int _maxItems;

            public Writer(int maxItems) { _maxItems = maxItems; }

            public override string ToString() => _text.ToString().TrimEnd('\n');

            public void WriteStatics(Type type)
            {
                Line(0, $"{type.FullName} (static)");
                WriteMembers(null, type, true, 1, 1);
            }

            public void WriteInstance(object target, int depth)
            {
                Line(0, target is UnityEngine.Object ? FormatValue(target) : TypeName(target.GetType()));
                if (!target.GetType().IsValueType) _onPath.Add(target);
                WriteMembers(target, target.GetType(), false, depth, 1);
            }

            private void WriteMembers(object owner, Type type, bool statics, int depth, int indent)
            {
                foreach (var member in MembersOf(type, statics))
                {
                    object value;
                    try { value = member.Read(owner); }
                    catch (Exception ex) // a dump reports unreadable members instead of aborting
                    {
                        Line(indent, $"{member.Label}: <{(ex.InnerException ?? ex).GetType().Name}: {(ex.InnerException ?? ex).Message}>");
                        continue;
                    }
                    WriteEntry(member.Label, value, depth, indent);
                }
            }

            private void WriteEntry(string label, object value, int depth, int indent)
            {
                if (IsLeaf(value)) { Line(indent, $"{label}: {FormatValue(value)}"); return; }
                if (value is IEnumerable items) { WriteCollection(label, items, depth, indent); return; }
                var typeName = TypeName(value.GetType());
                if (_onPath.Contains(value)) { Line(indent, $"{label}: {typeName} (cycle)"); return; }
                Line(indent, $"{label}: {typeName}");
                if (depth <= 1) return;
                WriteNested(value, depth, indent);
            }

            private void WriteNested(object value, int depth, int indent)
            {
                var isReference = !value.GetType().IsValueType;
                if (isReference) _onPath.Add(value);
                WriteMembers(value, value.GetType(), false, depth - 1, indent + 1);
                if (isReference) _onPath.Remove(value);
            }

            private void WriteCollection(string label, IEnumerable items, int depth, int indent)
            {
                Line(indent, $"{label}: {FormatValue(items, _maxItems)}");
                if (depth <= 1) return;
                var position = 0;
                foreach (var item in items)
                {
                    if (position == _maxItems) break;
                    if (!IsLeaf(item)) WriteEntry($"[{position}]", item, depth - 1, indent + 1);
                    position++;
                }
            }

            private void Line(int indent, string text)
            {
                _text.Append(' ', indent * 2).Append(text).Append('\n');
            }
        }

        private readonly struct DumpMember
        {
            public readonly string Label;
            public readonly Func<object, object> Read;

            public DumpMember(string label, Func<object, object> read)
            {
                Label = label;
                Read = read;
            }
        }

        private static IEnumerable<DumpMember> MembersOf(Type type, bool statics)
        {
            var scope = statics ? BindingFlags.Static : BindingFlags.Instance;
            for (var t = type; t != null && t != typeof(object) && t != typeof(UnityEngine.Object); t = t.BaseType)
            {
                foreach (var field in t.GetFields(Declared | scope).Where(IsDumpable))
                    yield return new DumpMember((field.IsPublic ? "" : "-") + field.Name, owner => field.GetValue(owner));
                foreach (var property in t.GetProperties(Declared | scope).Where(p => IsDumpable(p, t)))
                    yield return new DumpMember(property.Name, owner => property.GetValue(owner));
            }
        }

        private static bool IsDumpable(FieldInfo field)
        {
            return !field.Name.Contains("<") && !field.IsDefined(typeof(ObsoleteAttribute), true);
        }

        private static bool IsDumpable(PropertyInfo property, Type declaringType)
        {
            var getter = property.GetGetMethod(false);
            if (getter == null || property.GetIndexParameters().Length > 0) return false;
            if (property.IsDefined(typeof(ObsoleteAttribute), true)) return false;
            return !(declaringType.Namespace == "UnityEngine" && InstantiatingProperties.Contains(property.Name));
        }
    }
}
