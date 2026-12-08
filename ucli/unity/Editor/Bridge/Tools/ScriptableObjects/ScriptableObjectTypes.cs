using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>ScriptableObject classes by name: a full name, or a short name only one class has.</summary>
    internal static class ScriptableObjectTypes
    {
        /// <summary>True with the class; false with the reason (no such class, or the short name's candidates).</summary>
        public static bool TryResolve(string name, out Type type, out string message)
        {
            type = null;
            message = null;
            if (string.IsNullOrWhiteSpace(name))
            {
                message = "a type name is required";
                return false;
            }
            var wanted = name.Trim();
            var candidates = new List<Type>();
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (System.Reflection.ReflectionTypeLoadException ex)
                {
                    types = ex.Types.Where(loaded => loaded != null).ToArray();
                }
                foreach (var candidate in types)
                {
                    if (!typeof(ScriptableObject).IsAssignableFrom(candidate) || candidate.IsAbstract || candidate.IsGenericTypeDefinition) continue;
                    if (candidate.FullName == wanted)
                    {
                        type = candidate;
                        return true;
                    }
                    if (candidate.Name == wanted) candidates.Add(candidate);
                }
            }
            if (candidates.Count == 1)
            {
                type = candidates[0];
                return true;
            }
            message = candidates.Count == 0
                ? $"ScriptableObject type not found: '{name}'"
                : $"'{name}' is ambiguous: {string.Join(", ", candidates.Select(candidate => candidate.FullName))}";
            return false;
        }
    }
}
