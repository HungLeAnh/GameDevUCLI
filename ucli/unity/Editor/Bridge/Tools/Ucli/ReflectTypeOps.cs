using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `reflect search | get-type | get-member`: what Unity and project C# types look like, without opening a source file.
    /// search: query, scope (unity | packages | project | all; default unity), 25 hits at most. get-type: class_name.
    /// get-member: class_name, member_name. A name that does not resolve is a normal answer (`found: false`), and a short
    /// name two types share is answered with both full names (`ambiguous: true`) instead of picking one.
    /// </summary>
    internal static class ReflectTypeOps
    {
        private const int MaxSearchResults = 25;
        private static readonly string[] Scopes = { "unity", "packages", "project", "all" };
        private static readonly BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        private static readonly BindingFlags WithInherited = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

        // ---- search ----------------------------------------------------------------------------

        public static UcliToolResult Search(JObject parameters)
        {
            var query = parameters?["query"]?.ToString();
            if (string.IsNullOrEmpty(query)) return UcliToolResult.Fail("'query' parameter is required for search.");
            var scope = (parameters["scope"]?.ToString() ?? "unity").ToLowerInvariant();
            if (Array.IndexOf(Scopes, scope) < 0)
                return UcliToolResult.Fail($"Invalid scope: '{scope}'. Supported: unity, packages, project, all.");

            var ranked = RankedMatches(query.ToLowerInvariant(), scope);
            var results = ranked.Take(MaxSearchResults).Select(match => Describe(match.Type)).ToArray();
            return UcliToolResult.Ok(new JObject
            {
                ["query"] = query,
                ["scope"] = scope,
                ["count"] = results.Length,
                ["results"] = new JArray(results),
                ["truncated"] = ranked.Count > MaxSearchResults,
            }, $"Found {results.Length} type(s) matching '{query}' (scope: {scope}).");
        }

        private static List<(Type Type, int Rank)> RankedMatches(string query, string scope)
        {
            var matches = new List<(Type, int)>();
            foreach (var assembly in ReflectTypeIndex.All().Where(a => ReflectTypeIndex.InScope(a.Name, scope)))
            {
                foreach (var type in assembly.Types)
                {
                    var rank = RankOf(type, query);
                    if (rank >= 0) matches.Add((type, rank));
                }
            }
            return matches.OrderBy(m => m.Item2).ThenBy(m => m.Item1.FullName, StringComparer.InvariantCulture).ToList();
        }

        /// <summary>0 = the name is the query, 1 = it starts with it, 2 = it contains it, -1 = no match.</summary>
        private static int RankOf(Type type, string query)
        {
            var name = type.Name.ToLowerInvariant();
            var fullName = type.FullName?.ToLowerInvariant() ?? name;
            if (name == query || fullName == query) return 0;
            if (name.StartsWith(query)) return 1;
            return name.Contains(query) || fullName.Contains(query) ? 2 : -1;
        }

        private static JObject Describe(Type type) => new JObject
        {
            ["name"] = type.Name,
            ["full_name"] = type.FullName,
            ["namespace"] = type.Namespace,
            ["assembly"] = type.Assembly.GetName().Name,
            ["is_class"] = type.IsClass,
            ["is_enum"] = type.IsEnum,
            ["is_interface"] = type.IsInterface,
            ["is_struct"] = type.IsValueType && !type.IsEnum,
        };

        // ---- get-type ----------------------------------------------------------------------------

        public static UcliToolResult GetType(JObject parameters)
        {
            var className = parameters?["class_name"]?.ToString();
            if (string.IsNullOrEmpty(className)) return UcliToolResult.Fail("'class_name' parameter is required for get_type.");
            var outcome = Lookup(className, "Use the fully qualified name (e.g., 'UnityEngine.UI.Button') to disambiguate.");
            if (outcome.Answer != null) return outcome.Answer;
            var type = outcome.Type;
            if (type.IsGenericTypeDefinition) return UcliToolResult.Ok(OpenGenericSummary(type), $"Type info for '{type.Name}'.");

            var obsolete = ObsoleteNames(type);
            return UcliToolResult.Ok(new JObject
            {
                ["found"] = true,
                ["name"] = ReflectFormat.TypeName(type),
                ["full_name"] = type.FullName,
                ["namespace"] = type.Namespace,
                ["assembly"] = type.Assembly.GetName().Name,
                ["base_class"] = type.BaseType != null ? ReflectFormat.TypeName(type.BaseType) : (JToken)JValue.CreateNull(),
                ["interfaces"] = new JArray(ReflectFormat.Sorted(type.GetInterfaces().Select(ReflectFormat.TypeName))),
                ["is_abstract"] = type.IsAbstract,
                ["is_sealed"] = type.IsSealed,
                ["is_static"] = type.IsAbstract && type.IsSealed,
                ["is_enum"] = type.IsEnum,
                ["is_interface"] = type.IsInterface,
                ["members"] = new JObject
                {
                    ["methods"] = new JArray(ReflectFormat.Sorted(type.GetMethods(Declared).Where(m => !m.IsSpecialName).Select(m => m.Name))),
                    ["properties"] = new JArray(ReflectFormat.Sorted(type.GetProperties(Declared).Select(p => p.Name))),
                    ["fields"] = new JArray(ReflectFormat.Sorted(type.GetFields(Declared).Select(f => f.Name))),
                    ["events"] = new JArray(ReflectFormat.Sorted(type.GetEvents(Declared).Select(e => e.Name))),
                },
                ["extension_methods"] = new JArray(ReflectFormat.Sorted(ReflectTypeIndex.ExtensionMethods(type).Select(m => m.Name))),
                ["obsolete_members"] = new JArray(obsolete),
            }, $"Type info for '{ReflectFormat.TypeName(type)}'.");
        }

        private static JObject OpenGenericSummary(Type type) => new JObject
        {
            ["found"] = true,
            ["name"] = type.Name,
            ["full_name"] = type.FullName,
            ["namespace"] = type.Namespace,
            ["assembly"] = type.Assembly.GetName().Name,
            ["is_generic_type_definition"] = true,
            ["hint"] = "Open generic type — consult docs for member details.",
        };

        private static string[] ObsoleteNames(Type type)
        {
            var names = type.GetMethods(Declared).Where(m => !m.IsSpecialName && IsObsolete(m)).Select(m => m.Name)
                .Concat(type.GetProperties(Declared).Where(IsObsolete).Select(p => p.Name))
                .Concat(type.GetFields(Declared).Where(IsObsolete).Select(f => f.Name))
                .Concat(type.GetEvents(Declared).Where(IsObsolete).Select(e => e.Name));
            return ReflectFormat.Sorted(names);
        }

        private static bool IsObsolete(MemberInfo member) => member.GetCustomAttribute<ObsoleteAttribute>() != null;

        // ---- get-member --------------------------------------------------------------------------

        public static UcliToolResult GetMember(JObject parameters)
        {
            var className = parameters?["class_name"]?.ToString();
            if (string.IsNullOrEmpty(className)) return UcliToolResult.Fail("'class_name' parameter is required for get_member.");
            var memberName = parameters["member_name"]?.ToString();
            if (string.IsNullOrEmpty(memberName)) return UcliToolResult.Fail("'member_name' parameter is required for get_member.");

            var outcome = Lookup(className, "Use the fully qualified name to disambiguate before requesting member details.");
            if (outcome.Answer != null) return outcome.Answer;
            var type = outcome.Type;
            if (type.IsGenericTypeDefinition)
            {
                return UcliToolResult.Ok(new JObject
                {
                    ["found"] = false,
                    ["type_name"] = type.FullName,
                    ["member_name"] = memberName,
                    ["is_generic_type_definition"] = true,
                    ["hint"] = "Open generic type — consult docs for member details.",
                }, $"Open generic type '{type.Name}' — consult docs for member details.");
            }
            return DescribeMember(type, memberName);
        }

        private static UcliToolResult DescribeMember(Type type, string memberName)
        {
            var typeName = ReflectFormat.TypeName(type);
            var found = $"Member '{memberName}' on '{typeName}'.";
            var methods = type.GetMethods(WithInherited).Where(m => !m.IsSpecialName && m.Name == memberName).ToArray();
            if (methods.Length > 0) return UcliToolResult.Ok(MethodMember(typeName, memberName, "method", methods), found);

            var property = type.GetProperties(WithInherited).FirstOrDefault(p => p.Name == memberName);
            if (property != null) return UcliToolResult.Ok(PropertyMember(type, typeName, property), found);

            var field = type.GetFields(WithInherited).FirstOrDefault(f => f.Name == memberName);
            if (field != null) return UcliToolResult.Ok(FieldMember(type, typeName, field), found);

            var evt = type.GetEvents(WithInherited).FirstOrDefault(e => e.Name == memberName);
            if (evt != null) return UcliToolResult.Ok(EventMember(type, typeName, evt), found);

            var extensions = ReflectTypeIndex.ExtensionMethods(type).Where(m => m.Name == memberName).ToArray();
            if (extensions.Length > 0)
            {
                var member = MethodMember(typeName, memberName, "extension_method", extensions);
                member["declaring_type"] = ReflectFormat.TypeName(extensions[0].DeclaringType);
                return UcliToolResult.Ok(member, $"Extension method '{memberName}' on '{typeName}'.");
            }
            return UcliToolResult.Ok(new JObject { ["found"] = false, ["type_name"] = typeName, ["member_name"] = memberName },
                $"Member '{memberName}' not found on '{typeName}'.");
        }

        private static JObject MethodMember(string typeName, string memberName, string kind, MethodInfo[] methods) => new JObject
        {
            ["found"] = true,
            ["type_name"] = typeName,
            ["member_name"] = memberName,
            ["member_type"] = kind,
            ["overload_count"] = methods.Length,
            ["overloads"] = new JArray(methods.Select(ReflectFormat.MethodDetail)),
        };

        private static JObject PropertyMember(Type type, string typeName, PropertyInfo property) => new JObject
        {
            ["found"] = true,
            ["type_name"] = typeName,
            ["member_name"] = property.Name,
            ["member_type"] = "property",
            ["property_type"] = ReflectFormat.TypeName(property.PropertyType),
            ["can_read"] = property.CanRead,
            ["can_write"] = property.CanWrite,
            ["is_static"] = (property.GetMethod ?? property.SetMethod)?.IsStatic ?? false,
            ["is_obsolete"] = IsObsolete(property),
            ["declaring_type"] = ReflectFormat.DeclaringTypeOrNull(property.DeclaringType, type),
        };

        private static JObject FieldMember(Type type, string typeName, FieldInfo field) => new JObject
        {
            ["found"] = true,
            ["type_name"] = typeName,
            ["member_name"] = field.Name,
            ["member_type"] = "field",
            ["field_type"] = ReflectFormat.TypeName(field.FieldType),
            ["is_static"] = field.IsStatic,
            ["is_readonly"] = field.IsInitOnly,
            ["is_constant"] = field.IsLiteral,
            ["constant_value"] = field.IsLiteral ? ConstantToken(field.GetRawConstantValue()) : JValue.CreateNull(),
            ["is_obsolete"] = IsObsolete(field),
            ["declaring_type"] = ReflectFormat.DeclaringTypeOrNull(field.DeclaringType, type),
        };

        private static JToken ConstantToken(object value) => value == null ? JValue.CreateNull() : JToken.FromObject(value);

        private static JObject EventMember(Type type, string typeName, EventInfo evt) => new JObject
        {
            ["found"] = true,
            ["type_name"] = typeName,
            ["member_name"] = evt.Name,
            ["member_type"] = "event",
            ["event_handler_type"] = ReflectFormat.TypeName(evt.EventHandlerType),
            ["is_obsolete"] = IsObsolete(evt),
            ["declaring_type"] = ReflectFormat.DeclaringTypeOrNull(evt.DeclaringType, type),
        };

        // ---- name lookup -------------------------------------------------------------------------

        private struct NameLookup
        {
            public Type Type;
            public UcliToolResult Answer;
        }

        /// <summary>The type a name means, or the answer to give instead: an ambiguity list, or `found: false`.</summary>
        private static NameLookup Lookup(string className, string ambiguityHint)
        {
            var normalized = NormalizeGeneric(className);
            if (!normalized.Contains('.') && !normalized.Contains('`'))
            {
                var twins = ReflectTypeIndex.WithShortName(normalized);
                if (twins.Count > 1) return new NameLookup { Answer = Ambiguous(className, twins, ambiguityHint) };
            }
            var type = ReflectTypeIndex.Resolve(normalized);
            if (type != null) return new NameLookup { Type = type };
            return new NameLookup
            {
                Answer = UcliToolResult.Ok(new JObject { ["found"] = false, ["query"] = className }, $"Type '{className}' not found."),
            };
        }

        private static UcliToolResult Ambiguous(string className, List<Type> twins, string hint) => UcliToolResult.Ok(new JObject
        {
            ["found"] = true,
            ["ambiguous"] = true,
            ["query"] = className,
            ["matches"] = new JArray(ReflectFormat.Sorted(twins.Select(t => t.FullName))),
            ["hint"] = hint,
        }, $"Ambiguous type name '{className}'.");

        /// <summary>`List&lt;T&gt;` and `Dictionary&lt;K,V&gt;` name the open generic: List`1, Dictionary`2.</summary>
        private static string NormalizeGeneric(string name)
        {
            var match = Regex.Match(name, @"^(.+)<(.+)>$");
            if (!match.Success) return name;
            var arguments = 1;
            var depth = 0;
            foreach (var c in match.Groups[2].Value)
            {
                if (c == '<') depth++;
                else if (c == '>') depth--;
                else if (c == ',' && depth == 0) arguments++;
            }
            return $"{match.Groups[1].Value}`{arguments}";
        }
    }
}
