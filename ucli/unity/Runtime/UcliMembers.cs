using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Ucli
{
    /// <summary>Field, property and method access by name, public or not, instance or static, walking base types.</summary>
    internal static class UcliMembers
    {
        private const BindingFlags DeclaredMembers = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        private const int MaxSuggestions = 10;

        public static object Read(PathNode node, string name)
        {
            var type = node.RuntimeType;
            var member = FindDataMember(type, name) ?? throw MissingMember(type, name, false);
            RequireReachable(node, member, name);
            try
            {
                if (member is FieldInfo field) return field.GetValue(field.IsStatic ? null : node.Value);
                var property = (PropertyInfo)member;
                var getter = property.GetGetMethod(true) ?? throw new UcliPathException($"'{name}' on {type.Name} is write-only");
                return property.GetValue(getter.IsStatic ? null : node.Value);
            }
            catch (TargetInvocationException ex) { throw Threw(name, ex); }
        }

        public static void Write(PathNode owner, string name, Func<Type, object> makeValue)
        {
            var type = owner.RuntimeType;
            var member = FindDataMember(type, name) ?? throw MissingMember(type, name, false);
            RequireReachable(owner, member, name);
            if (!owner.IsStatic && !IsStaticMember(member) && type.IsValueType)
                throw new UcliPathException($"cannot set '{name}' on a {type.Name} value type (it is a copy). Assign the whole value to the member that holds it, e.g. set <path> (x,y,z)");
            try
            {
                if (member is FieldInfo field) WriteField(field, owner, name, makeValue);
                else WriteProperty((PropertyInfo)member, owner, name, makeValue);
            }
            catch (TargetInvocationException ex) { throw Threw(name, ex); }
        }

        public static object Invoke(PathNode node, string name, IReadOnlyList<Func<Type, object>> args)
        {
            var type = node.RuntimeType;
            var named = MethodsNamed(type, name);
            if (named.Count == 0) throw MissingMember(type, name, true);
            var fitting = named.Where(m => AcceptsArgumentCount(m, args.Count)).ToList();
            if (fitting.Count == 0)
                throw new UcliPathException($"no overload of '{name}' takes {args.Count} argument(s); candidates: {Signatures(named)}");
            var failure = "";
            foreach (var method in fitting)
            {
                if (node.IsStatic && !method.IsStatic) { failure = $"{name} is an instance method; reach an instance with S: or G:"; continue; }
                if (!TryBindArguments(method, args, out var bound, out failure)) continue;
                try { return method.Invoke(method.IsStatic ? null : node.Value, bound); }
                catch (TargetInvocationException ex) { throw Threw(name, ex); }
            }
            throw new UcliPathException($"no overload of '{name}' accepts these arguments ({failure}); candidates: {Signatures(fitting)}");
        }

        private static void WriteField(FieldInfo field, PathNode owner, string name, Func<Type, object> makeValue)
        {
            if (field.IsInitOnly || field.IsLiteral) throw new UcliPathException($"'{name}' is read-only");
            field.SetValue(field.IsStatic ? null : owner.Value, makeValue(field.FieldType));
        }

        private static void WriteProperty(PropertyInfo property, PathNode owner, string name, Func<Type, object> makeValue)
        {
            var setter = property.GetSetMethod(true) ?? throw new UcliPathException($"'{name}' has no setter");
            property.SetValue(setter.IsStatic ? null : owner.Value, makeValue(property.PropertyType));
        }

        private static MemberInfo FindDataMember(Type type, string name)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                var found = t.GetMember(name, MemberTypes.Field | MemberTypes.Property, DeclaredMembers)
                    .FirstOrDefault(m => !(m is PropertyInfo p) || p.GetIndexParameters().Length == 0);
                if (found != null) return found;
            }
            return null;
        }

        private static List<MethodInfo> MethodsNamed(Type type, string name)
        {
            var seen = new HashSet<string>();
            var methods = new List<MethodInfo>();
            for (var t = type; t != null; t = t.BaseType)
            {
                foreach (var method in t.GetMethods(DeclaredMembers))
                {
                    if (method.Name == name && !method.IsGenericMethodDefinition && seen.Add(Signature(method)))
                        methods.Add(method);
                }
            }
            return methods;
        }

        private static bool AcceptsArgumentCount(MethodInfo method, int count)
        {
            var parameters = method.GetParameters();
            return count <= parameters.Length && parameters.Skip(count).All(p => p.HasDefaultValue);
        }

        private static bool TryBindArguments(MethodInfo method, IReadOnlyList<Func<Type, object>> args, out object[] bound, out string failure)
        {
            var parameters = method.GetParameters();
            bound = new object[parameters.Length];
            failure = "";
            for (var i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].ParameterType.IsByRef) { failure = "ref/out parameters are not supported"; return false; }
                if (i >= args.Count) { bound[i] = parameters[i].DefaultValue; continue; }
                try { bound[i] = args[i](parameters[i].ParameterType); }
                catch (UcliPathException ex) { failure = $"argument {i + 1}: {ex.Message}"; return false; }
            }
            return true;
        }

        private static void RequireReachable(PathNode node, MemberInfo member, string name)
        {
            if (node.IsStatic && !IsStaticMember(member))
                throw new UcliPathException($"'{name}' is an instance member of {node.StaticType.Name}; reach an instance with S: or G:");
        }

        private static bool IsStaticMember(MemberInfo member)
        {
            if (member is FieldInfo field) return field.IsStatic;
            var accessor = ((PropertyInfo)member).GetGetMethod(true) ?? ((PropertyInfo)member).GetSetMethod(true);
            return accessor != null && accessor.IsStatic;
        }

        private static UcliPathException MissingMember(Type type, string name, bool includeMethods)
        {
            var suggestions = Suggest(type, name, includeMethods);
            var message = $"no member '{name}' on {type.Name}";
            if (!includeMethods && MethodsNamed(type, name).Count > 0)
                return new UcliPathException($"'{name}' is a method of {type.Name}; use invoke");
            return new UcliPathException(suggestions.Count == 0 ? message : $"{message} (did you mean: {string.Join(", ", suggestions)})");
        }

        private static List<string> Suggest(Type type, string prefix, bool includeMethods)
        {
            var names = new List<string>();
            for (var t = type; t != null; t = t.BaseType)
            {
                names.AddRange(t.GetFields(DeclaredMembers).Select(f => f.Name));
                names.AddRange(t.GetProperties(DeclaredMembers).Where(p => p.GetIndexParameters().Length == 0).Select(p => p.Name));
                if (includeMethods) names.AddRange(t.GetMethods(DeclaredMembers).Where(m => !m.IsSpecialName).Select(m => m.Name));
            }
            return names
                .Where(n => !n.Contains("<") && n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Distinct()
                .OrderBy(n => n, StringComparer.Ordinal)
                .Take(MaxSuggestions)
                .ToList();
        }

        private static string Signatures(IEnumerable<MethodInfo> methods)
        {
            return string.Join("; ", methods.Select(Signature));
        }

        private static string Signature(MethodInfo method)
        {
            var parameters = string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name));
            return $"{method.Name}({parameters})";
        }

        private static UcliPathException Threw(string name, TargetInvocationException ex)
        {
            var inner = ex.InnerException ?? ex;
            return new UcliPathException($"{name} threw {inner.GetType().Name}: {inner.Message}");
        }
    }
}
