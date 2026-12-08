using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The public types of every loaded assembly, for `reflect`: name resolution, the assemblies a search scope covers,
    /// and the extension methods Unity's own assemblies define for a type. Rebuilt when the set of loaded assemblies changes.
    /// </summary>
    internal static class ReflectTypeIndex
    {
        public sealed class AssemblyTypes
        {
            public string Name;
            public Type[] Types;
        }

        private static readonly string[] NamespacePrefixes =
        {
            "UnityEngine.", "UnityEditor.", "UnityEngine.UI.", "Unity.Cinemachine.", "UnityEngine.AI.",
            "UnityEngine.Rendering.Universal.", "UnityEngine.Rendering.HighDefinition.", "UnityEngine.InputSystem.",
            "UnityEngine.ProBuilder.", "UnityEngine.Tilemaps.", "UnityEngine.EventSystems.", "UnityEngine.Rendering.",
            "UnityEngine.SceneManagement.", "UnityEngine.Animations.", "UnityEngine.Playables.", "UnityEngine.UIElements.",
        };

        /// <summary>Assemblies `packages` leaves out: the .NET class libraries.</summary>
        private static readonly string[] RuntimeLibraryPrefixes = { "System", "mscorlib", "netstandard" };
        private static readonly string[] ProjectAssemblies = { "Assembly-CSharp", "Assembly-CSharp-Editor" };
        private static readonly string[] ProjectFirstpassPrefixes = { "Assembly-CSharp-firstpass", "Assembly-CSharp-Editor-firstpass" };
        private static readonly string[] UnityAssemblyPrefixes = { "UnityEngine", "UnityEditor", "Unity." };

        private static List<AssemblyTypes> _index;
        private static int _assemblyCount = -1;

        public static IReadOnlyList<AssemblyTypes> All()
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            if (_index != null && assemblies.Length == _assemblyCount) return _index;
            _index = assemblies.Select(Describe).Where(a => a != null).ToList();
            _assemblyCount = assemblies.Length;
            return _index;
        }

        public static bool InScope(string assemblyName, string scope)
        {
            if (scope == "all") return true;
            if (scope == "unity") return IsUnityAssembly(assemblyName);
            if (scope == "packages") return !StartsWithAny(assemblyName, RuntimeLibraryPrefixes);
            if (scope == "project")
                return Array.IndexOf(ProjectAssemblies, assemblyName) >= 0 || StartsWithAny(assemblyName, ProjectFirstpassPrefixes);
            return false;
        }

        /// <summary>The type of that full name (a Unity namespace may be left off); a runtime type wins over an Editor one.</summary>
        public static Type Resolve(string name)
        {
            var found = ExactMatch(name);
            if (found != null) return found;
            foreach (var prefix in NamespacePrefixes)
            {
                found = ExactMatch(prefix + name);
                if (found != null) return found;
            }
            return null;
        }

        public static List<Type> WithShortName(string name) =>
            All().SelectMany(a => a.Types).Where(t => t.Name == name).ToList();

        /// <summary>Public extension methods in Unity's assemblies whose first parameter accepts the type.</summary>
        public static IEnumerable<MethodInfo> ExtensionMethods(Type target)
        {
            foreach (var assembly in All().Where(a => IsUnityAssembly(a.Name)))
            {
                foreach (var holder in assembly.Types.Where(t => t.IsAbstract && t.IsSealed && t.IsDefined(typeof(ExtensionAttribute), false)))
                {
                    foreach (var method in PublicStaticMethods(holder))
                    {
                        if (method.IsDefined(typeof(ExtensionAttribute), false) && Extends(method, target)) yield return method;
                    }
                }
            }
        }

        private static AssemblyTypes Describe(Assembly assembly)
        {
            try
            {
                return new AssemblyTypes { Name = assembly.GetName().Name, Types = assembly.GetExportedTypes() };
            }
            catch (Exception)
            {
                return null; // dynamic assemblies and ones that fail to load their types have nothing to list
            }
        }

        private static Type ExactMatch(string fullName)
        {
            Type editorMatch = null;
            foreach (var assembly in All())
            {
                var match = assembly.Types.FirstOrDefault(t => t.FullName == fullName);
                if (match == null) continue;
                if (!assembly.Name.StartsWith("UnityEditor")) return match;
                editorMatch = editorMatch ?? match;
            }
            return editorMatch;
        }

        private static bool IsUnityAssembly(string name) => StartsWithAny(name, UnityAssemblyPrefixes);

        private static bool StartsWithAny(string name, string[] prefixes) =>
            prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));

        private static MethodInfo[] PublicStaticMethods(Type holder)
        {
            try
            {
                return holder.GetMethods(BindingFlags.Public | BindingFlags.Static);
            }
            catch (Exception)
            {
                return new MethodInfo[0];
            }
        }

        private static bool Extends(MethodInfo method, Type target)
        {
            var first = method.GetParameters().FirstOrDefault()?.ParameterType;
            if (first == null) return false;
            if (first.IsAssignableFrom(target)) return true;
            return first.IsGenericType && SharesGenericDefinition(first, target);
        }

        private static bool SharesGenericDefinition(Type generic, Type target)
        {
            var definition = generic.GetGenericTypeDefinition();
            if (target.IsGenericType && target.GetGenericTypeDefinition() == definition) return true;
            return target.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == definition);
        }
    }
}
