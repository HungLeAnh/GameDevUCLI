using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>How `reflect` prints types and methods: C# keywords for primitives, `Name<Arg>` for generics, `Outer.Inner` for nested types.</summary>
    internal static class ReflectFormat
    {
        public static string TypeName(Type type)
        {
            if (type == null) return "null";
            var keyword = KeywordOf(type);
            if (keyword != null) return keyword;
            if (type.IsArray) return TypeName(type.GetElementType()) + "[]";
            if (type.IsByRef) return TypeName(type.GetElementType());
            if (type.IsGenericType)
            {
                var name = type.Name;
                var tick = name.IndexOf('`');
                if (tick > 0) name = name.Substring(0, tick);
                return $"{name}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>";
            }
            return type.IsNested && type.DeclaringType != null ? TypeName(type.DeclaringType) + "." + type.Name : type.Name;
        }

        /// <summary>Names in the order the client has always shown them: by culture, so `health` comes before `Limit`.</summary>
        public static string[] Sorted(IEnumerable<string> names) =>
            names.Distinct().OrderBy(n => n, StringComparer.InvariantCulture).ToArray();

        public static JObject MethodDetail(MethodInfo method)
        {
            var obsolete = method.GetCustomAttribute<ObsoleteAttribute>();
            return new JObject
            {
                ["signature"] = Signature(method),
                ["return_type"] = TypeName(method.ReturnType),
                ["parameters"] = new JArray(method.GetParameters().Select(ParameterDetail)),
                ["is_static"] = method.IsStatic,
                ["is_virtual"] = method.IsVirtual && !method.IsFinal,
                ["is_abstract"] = method.IsAbstract,
                ["is_generic"] = method.IsGenericMethod,
                ["generic_arguments"] = method.IsGenericMethod
                    ? new JArray(method.GetGenericArguments().Select(a => a.Name))
                    : (JToken)JValue.CreateNull(),
                ["is_obsolete"] = obsolete != null,
                ["obsolete_message"] = obsolete?.Message == null ? (JToken)JValue.CreateNull() : obsolete.Message,
                ["declaring_type"] = DeclaringTypeOrNull(method.DeclaringType, method.ReflectedType),
            };
        }

        public static JToken DeclaringTypeOrNull(Type declaring, Type reflected) =>
            declaring == reflected ? (JToken)JValue.CreateNull() : TypeName(declaring);

        private static JObject ParameterDetail(ParameterInfo parameter) => new JObject
        {
            ["name"] = parameter.Name,
            ["type"] = Modifier(parameter) + TypeName(parameter.ParameterType),
            ["has_default"] = parameter.HasDefaultValue,
            ["default_value"] = parameter.HasDefaultValue ? DefaultValue(parameter.DefaultValue) : JValue.CreateNull(),
            ["is_params"] = parameter.IsDefined(typeof(ParamArrayAttribute)),
        };

        private static string Signature(MethodInfo method)
        {
            var name = method.Name;
            if (method.IsGenericMethod) name += "<" + string.Join(", ", method.GetGenericArguments().Select(a => a.Name)) + ">";
            var parameters = method.GetParameters().Select(p =>
                (p.IsDefined(typeof(ParamArrayAttribute)) ? "params " : Modifier(p)) + TypeName(p.ParameterType) + " " + p.Name);
            return $"{(method.IsStatic ? "static " : "")}{TypeName(method.ReturnType)} {name}({string.Join(", ", parameters)})";
        }

        /// <summary>The C# keyword for a built-in type (void, object and the TypeCode primitives), or null.</summary>
        private static string KeywordOf(Type type)
        {
            if (type == typeof(void)) return "void";
            if (type == typeof(object)) return "object";
            if (type.IsEnum || type.HasElementType) return null;
            switch (Type.GetTypeCode(type))
            {
                case TypeCode.String: return "string";
                case TypeCode.Boolean: return "bool";
                case TypeCode.Char: return "char";
                case TypeCode.Single: return "float";
                case TypeCode.Double: return "double";
                case TypeCode.Decimal: return "decimal";
                case TypeCode.SByte: return "sbyte";
                case TypeCode.Byte: return "byte";
                case TypeCode.Int16: return "short";
                case TypeCode.UInt16: return "ushort";
                case TypeCode.Int32: return "int";
                case TypeCode.UInt32: return "uint";
                case TypeCode.Int64: return "long";
                case TypeCode.UInt64: return "ulong";
                default: return null;
            }
        }

        private static string Modifier(ParameterInfo parameter)
        {
            if (parameter.IsOut) return "out ";
            return parameter.ParameterType.IsByRef ? "ref " : "";
        }

        private static JToken DefaultValue(object value)
        {
            if (value == null || value is DBNull || value is Missing) return "null";
            if (value is string text) return $"\"{text}\"";
            if (value is bool flag) return flag ? "true" : "false";
            return JToken.FromObject(value);
        }
    }
}
