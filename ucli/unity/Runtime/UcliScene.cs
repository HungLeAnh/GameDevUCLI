using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ucli
{
    /// <summary>Hierarchy paths and GameObject lookup over every loaded scene, DontDestroyOnLoad included.</summary>
    internal static class UcliScene
    {
        public static string PathOf(Transform transform)
        {
            var path = "";
            for (var t = transform; t != null; t = t.parent) path = "/" + t.name + path;
            return path;
        }

        public static IEnumerable<Transform> AllTransforms()
        {
            return Resources.FindObjectsOfTypeAll<Transform>()
                .Where(t => t.gameObject.scene.IsValid() && (t.hideFlags & HideFlags.HideInHierarchy) == 0);
        }

        /// <summary>"/A/B" walks from the scene roots; "name" or "A/B" matches any object whose path ends with it. Active objects win.</summary>
        public static GameObject FindGameObject(string path)
        {
            var wanted = (path ?? "").Trim();
            if (wanted.Length == 0) throw new UcliPathException("empty GameObject path");
            var candidates = wanted.StartsWith("/") ? MatchFromRoots(wanted.Substring(1)) : MatchBySuffix(wanted);
            var found = candidates
                .OrderBy(t => t.gameObject.activeInHierarchy ? 0 : 1)
                .ThenBy(PathOf, StringComparer.Ordinal)
                .FirstOrDefault();
            if (found == null) throw new UcliPathException($"no GameObject at '{wanted}'");
            return found.gameObject;
        }

        private static IEnumerable<Transform> MatchFromRoots(string relativePath)
        {
            var slash = relativePath.IndexOf('/');
            var rootName = slash < 0 ? relativePath : relativePath.Substring(0, slash);
            var rest = slash < 0 ? "" : relativePath.Substring(slash + 1);
            var roots = AllTransforms().Where(t => t.parent == null && t.name == rootName);
            foreach (var root in roots)
            {
                var match = rest.Length == 0 ? root : root.Find(rest);
                if (match != null) yield return match;
            }
        }

        private static IEnumerable<Transform> MatchBySuffix(string wanted)
        {
            var lastSlash = wanted.LastIndexOf('/');
            var leafName = lastSlash < 0 ? wanted : wanted.Substring(lastSlash + 1);
            var suffix = "/" + wanted;
            return AllTransforms().Where(t => t.name == leafName && PathOf(t).EndsWith(suffix, StringComparison.Ordinal));
        }
    }
}
