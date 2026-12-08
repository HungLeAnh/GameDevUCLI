using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Component type names a client sends: `BoxCollider`, `UnityEngine.BoxCollider`, `MyGame.Health`.</summary>
    internal static class ComponentTypes
    {
        // Types only change with a domain reload, which also resets statics, so answers are kept for the session.
        private static readonly Dictionary<string, KeyValuePair<Type, string>> Answers = new Dictionary<string, KeyValuePair<Type, string>>();

        /// <summary>
        /// Resolves a full name first, then a short name among all loaded Component types. A short name that more than one
        /// type has is an error listing them (UnityEngine types win when the other candidates are not Unity's).
        /// </summary>
        public static bool TryResolve(string name, out Type type, out string error)
        {
            type = null;
            error = null;
            if (string.IsNullOrWhiteSpace(name))
            {
                error = "A component type name is required.";
                return false;
            }
            var wanted = name.Trim();
            if (!Answers.TryGetValue(wanted, out var answer))
            {
                Search(wanted, out var found, out var problem);
                answer = new KeyValuePair<Type, string>(found, problem);
                Answers[wanted] = answer;
            }
            type = answer.Key;
            error = answer.Value;
            return type != null;
        }

        private static void Search(string wanted, out Type type, out string error)
        {
            type = null;
            error = null;
            var candidates = new List<Type>();
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                foreach (var candidate in TypesOf(assembly))
                {
                    if (!typeof(Component).IsAssignableFrom(candidate) || candidate.IsAbstract) continue;
                    if (candidate.FullName == wanted)
                    {
                        type = candidate;
                        return;
                    }
                    if (candidate.Name == wanted) candidates.Add(candidate);
                }
            }
            if (candidates.Count == 1)
            {
                type = candidates[0];
                return;
            }
            if (candidates.Count > 1)
            {
                var unity = candidates.Where(c => c.Namespace == "UnityEngine").ToList();
                if (unity.Count == 1)
                {
                    type = unity[0];
                    return;
                }
                error = $"Component type '{wanted}' is ambiguous: {string.Join(", ", candidates.Select(c => c.FullName))}. Use a fully-qualified name.";
                return;
            }
            error = $"Component type '{wanted}' not found. Use a fully-qualified name if needed.";
        }

        private static IEnumerable<Type> TypesOf(System.Reflection.Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (System.Reflection.ReflectionTypeLoadException partial)
            {
                return partial.Types.Where(t => t != null);
            }
            catch (Exception)
            {
                return Enumerable.Empty<Type>();
            }
        }
    }
}
