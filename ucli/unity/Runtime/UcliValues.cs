using System;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli
{
    /// <summary>Turns text, JSON tokens and loose objects into a value of a wanted type.</summary>
    internal static class UcliValues
    {
        private const int MaxEnumNamesListed = 10;

        public static bool IsNullOrDestroyed(object value)
        {
            return value == null || (value is UnityEngine.Object unityObject && !unityObject);
        }

        /// <summary>Value text of `set`: an object reference (G:/S:/A:), a (x,y,z) tuple, or a JSON literal (bare enum names allowed).</summary>
        public static object ParseText(string text, Type target)
        {
            var trimmed = (text ?? "").Trim();
            if (target != typeof(string) && LooksLikeReference(trimmed))
                return AdaptReference(UcliPath.Resolve(trimmed), target);
            if (target != typeof(string) && target != typeof(object) && LooksLikeTuple(trimmed))
                return ParseTuple(trimmed, target);
            return ParseLiteral(trimmed, target);
        }

        public static object FromToken(JToken token, Type target)
        {
            if (token.Type == JTokenType.Null || token.Type == JTokenType.Undefined) return NullFor(target);
            if (typeof(UnityEngine.Object).IsAssignableFrom(target)) return ReferenceFromToken(token, target);
            var enumType = Nullable.GetUnderlyingType(target) ?? target;
            if (enumType.IsEnum) return EnumFromToken(token, enumType);
            try { return token.ToObject(target); }
            catch (Exception ex) when (ex is JsonException || ex is InvalidCastException || ex is FormatException
                                       || ex is OverflowException || ex is ArgumentException)
            {
                throw new UcliPathException($"cannot convert {token} to {target.Name}: {ex.Message}");
            }
        }

        /// <summary>A value held by C# code (the U.* helpers); strings are parsed like `set` text unless the target is a string.</summary>
        public static object Coerce(object value, Type target)
        {
            if (IsNullOrDestroyed(value)) return NullFor(target);
            if (target.IsInstanceOfType(value)) return value;
            if (value is string text) return ParseText(text, target);
            var underlying = Nullable.GetUnderlyingType(target) ?? target;
            if (underlying.IsEnum && IsIntegral(value)) return Enum.ToObject(underlying, value);
            if (value is UnityEngine.Object reference && typeof(UnityEngine.Object).IsAssignableFrom(target))
                return AdaptReference(reference, target);
            if (value is IConvertible && typeof(IConvertible).IsAssignableFrom(underlying))
                return ChangeType(value, underlying, target);
            throw new UcliPathException($"cannot convert {value.GetType().Name} to {target.Name}");
        }

        private static object NullFor(Type target)
        {
            if (target.IsValueType && Nullable.GetUnderlyingType(target) == null)
                throw new UcliPathException($"null cannot be assigned to {target.Name}");
            return null;
        }

        private static bool LooksLikeReference(string text)
        {
            return text.Length > 2 && text[1] == ':' && (text[0] == 'G' || text[0] == 'S' || text[0] == 'A');
        }

        private static bool LooksLikeTuple(string text)
        {
            return text.Length > 1 && text[0] == '(' && text[text.Length - 1] == ')';
        }

        private static object ParseLiteral(string text, Type target)
        {
            JToken token;
            try { token = JToken.Parse(text); }
            catch (JsonReaderException) { return ParseBare(text, target); }
            return FromToken(token, target);
        }

        private static object ParseBare(string text, Type target)
        {
            var enumType = Nullable.GetUnderlyingType(target) ?? target;
            if (enumType.IsEnum) return ParseEnumName(text, enumType);
            if (target == typeof(string) || target == typeof(object)) return text;
            throw new UcliPathException($"cannot parse '{text}' as {target.Name} (use a JSON literal, a (x,y,z) tuple or a G:/S:/A: reference)");
        }

        private static object EnumFromToken(JToken token, Type enumType)
        {
            if (token.Type == JTokenType.Integer) return Enum.ToObject(enumType, (long)token);
            if (token.Type == JTokenType.String) return ParseEnumName((string)token, enumType);
            throw new UcliPathException($"{token} is not a {enumType.Name} value");
        }

        private static object ParseEnumName(string text, Type enumType)
        {
            try { return Enum.Parse(enumType, text, true); }
            catch (Exception ex) when (ex is ArgumentException || ex is OverflowException)
            {
                var names = string.Join(", ", Enum.GetNames(enumType).Take(MaxEnumNamesListed));
                throw new UcliPathException($"'{text}' is not a {enumType.Name} (values: {names})");
            }
        }

        private static object ReferenceFromToken(JToken token, Type target)
        {
            if (token.Type == JTokenType.String) return ParseText((string)token, target);
            throw new UcliPathException($"{target.Name} needs a G:/S:/A: reference, got {token}");
        }

        private static object ParseTuple(string text, Type target)
        {
            var parts = text.Substring(1, text.Length - 2).Split(',');
            var n = new float[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out n[i]))
                    throw new UcliPathException($"'{text}' is not a numeric tuple");
            }
            if (target == typeof(Vector2) && n.Length == 2) return new Vector2(n[0], n[1]);
            if (target == typeof(Vector3) && n.Length >= 2 && n.Length <= 3) return new Vector3(n[0], n[1], n.Length > 2 ? n[2] : 0f);
            if (target == typeof(Vector4) && n.Length >= 2 && n.Length <= 4)
                return new Vector4(n[0], n[1], n.Length > 2 ? n[2] : 0f, n.Length > 3 ? n[3] : 0f);
            if (target == typeof(Color) && n.Length >= 3 && n.Length <= 4) return new Color(n[0], n[1], n[2], n.Length > 3 ? n[3] : 1f);
            throw new UcliPathException($"cannot assign tuple {text} to {target.Name} (Vector2 takes 2 numbers, Vector3 2-3, Vector4 2-4, Color 3-4)");
        }

        /// <summary>Fits a resolved object to the target type: a GameObject gives its component, a component its GameObject or a sibling.</summary>
        private static object AdaptReference(object resolved, Type target)
        {
            if (IsNullOrDestroyed(resolved)) return NullFor(target);
            if (target.IsInstanceOfType(resolved)) return resolved;
            var gameObject = resolved as GameObject ?? (resolved as Component)?.gameObject;
            if (gameObject == null) throw new UcliPathException($"cannot assign {resolved.GetType().Name} to {target.Name}");
            if (target == typeof(GameObject)) return gameObject;
            if (typeof(Component).IsAssignableFrom(target))
            {
                var component = gameObject.GetComponent(target);
                if (component) return component;
            }
            throw new UcliPathException($"{UcliScene.PathOf(gameObject.transform)} has no {target.Name} to assign");
        }

        private static bool IsIntegral(object value)
        {
            return value is sbyte || value is byte || value is short || value is ushort
                   || value is int || value is uint || value is long || value is ulong;
        }

        private static object ChangeType(object value, Type underlying, Type target)
        {
            try { return Convert.ChangeType(value, underlying, CultureInfo.InvariantCulture); }
            catch (Exception ex) when (ex is InvalidCastException || ex is FormatException || ex is OverflowException)
            {
                throw new UcliPathException($"cannot convert {value} ({value.GetType().Name}) to {target.Name}: {ex.Message}");
            }
        }
    }
}
