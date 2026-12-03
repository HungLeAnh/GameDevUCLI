using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ucli
{
    public sealed class FindResult
    {
        public int Total;
        public List<string> Lines;
    }

    /// <summary>`find`: live objects by type name, or GameObjects by name. One `/path (Type)` line per hit.</summary>
    public static class UcliFind
    {
        /// <summary>A name that resolves to a type lists that type's live objects; otherwise it is matched against GameObject names (case-insensitive contains).</summary>
        public static FindResult Search(string query, int limit)
        {
            var wanted = (query ?? "").Trim();
            if (wanted.Length == 0) throw new UcliPathException("find needs a type name or a GameObject name");
            var type = UcliTypes.TryResolve(wanted);
            var lines = type != null ? ByType(type) : ByName(wanted);
            lines.Sort(StringComparer.Ordinal);
            return new FindResult { Total = lines.Count, Lines = limit > 0 ? lines.Take(limit).ToList() : lines };
        }

        private static List<string> ByType(Type type)
        {
            if (!typeof(UnityEngine.Object).IsAssignableFrom(type))
                throw new UcliPathException($"find lists UnityEngine.Object types, but {type.Name} is not one");
            return UnityEngine.Object.FindObjectsOfType(type, true).Select(Describe).ToList();
        }

        private static List<string> ByName(string fragment)
        {
            return UcliScene.AllTransforms()
                .Where(t => t.name.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(t => $"{UcliScene.PathOf(t)} (GameObject)")
                .ToList();
        }

        private static string Describe(UnityEngine.Object found)
        {
            var typeName = found.GetType().Name;
            if (found is Component component) return $"{UcliScene.PathOf(component.transform)} ({typeName})";
            if (found is GameObject gameObject) return $"{UcliScene.PathOf(gameObject.transform)} ({typeName})";
            return $"{found.name} ({typeName})";
        }
    }
}
