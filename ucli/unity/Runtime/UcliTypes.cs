using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Ucli
{
    /// <summary>Type lookup by short or full name across every loaded assembly. The index is rebuilt when new assemblies load.</summary>
    internal static class UcliTypes
    {
        private const int MaxCandidatesListed = 10;
        private static Dictionary<string, Type> _byFullName;
        private static Dictionary<string, List<Type>> _byShortName;
        private static int _indexedAssemblyCount = -1;

        public static Type Resolve(string name)
        {
            return TryResolve(name) ?? throw new UcliPathException($"type '{name}' not found in the loaded assemblies");
        }

        /// <summary>The type, or null when no loaded type has that name. Several types sharing a short name throw, listing them.</summary>
        public static Type TryResolve(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var wanted = name.Trim();
            var type = Lookup(wanted);
            if (type != null || !IndexIsStale()) return type;
            BuildIndex();
            return Lookup(wanted);
        }

        private static Type Lookup(string name)
        {
            if (_byFullName == null) BuildIndex();
            if (_byFullName.TryGetValue(name, out var exact)) return exact;
            if (!_byShortName.TryGetValue(name, out var candidates)) return null;
            if (candidates.Count == 1) return candidates[0];
            var listed = string.Join(", ", candidates.Take(MaxCandidatesListed).Select(c => c.FullName));
            throw new UcliPathException($"type name '{name}' is ambiguous: {listed}. Use the full name.");
        }

        private static bool IndexIsStale()
        {
            return _indexedAssemblyCount != AppDomain.CurrentDomain.GetAssemblies().Length;
        }

        private static void BuildIndex()
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            var byFull = new Dictionary<string, Type>();
            var byShort = new Dictionary<string, List<Type>>();
            foreach (var type in assemblies.Where(a => !a.IsDynamic).SelectMany(LoadableTypes))
            {
                if (type.Name.StartsWith("<")) continue;
                IndexType(type, byFull, byShort);
            }
            _byFullName = byFull;
            _byShortName = byShort;
            _indexedAssemblyCount = assemblies.Length;
        }

        private static void IndexType(Type type, Dictionary<string, Type> byFull, Dictionary<string, List<Type>> byShort)
        {
            if (type.FullName != null)
            {
                byFull[type.FullName] = type;
                byFull[type.FullName.Replace('+', '.')] = type;
            }
            if (type.IsNested) return; // nested types answer to their full name only, so Outer.Canvas never makes a short "Canvas" ambiguous
            if (!byShort.TryGetValue(type.Name, out var sameName)) byShort[type.Name] = sameName = new List<Type>();
            sameName.Add(type);
        }

        private static IEnumerable<Type> LoadableTypes(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null); }
        }
    }
}
