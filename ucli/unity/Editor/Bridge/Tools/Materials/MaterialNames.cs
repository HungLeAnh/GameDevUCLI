using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The shader property names a material answers to: aliases between pipelines (`_Color` / `_BaseColor`) and friendly names.</summary>
    internal static class MaterialNames
    {
        /// <summary>The name of a property the material has: <paramref name="name"/> itself, else its pipeline alias; the name unchanged when none fits.</summary>
        public static string Resolve(Material material, string name)
        {
            if (material == null || string.IsNullOrEmpty(name)) return name;
            foreach (var candidate in Candidates(name))
            {
                if (material.HasProperty(candidate)) return candidate;
            }
            return name;
        }

        /// <summary>The material's main color property: `_BaseColor`, `_Color`, `_MainColor`, `_Tint`, `_TintColor`; `_Color` when it has none.</summary>
        public static string MainColor(Material material)
        {
            if (material == null) return "_Color";
            foreach (var candidate in new[] { "_BaseColor", "_Color", "_MainColor", "_Tint", "_TintColor" })
            {
                if (material.HasProperty(candidate)) return candidate;
            }
            return "_Color";
        }

        private static string[] Candidates(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "_color": return new[] { "_Color", "_BaseColor" };
                case "_basecolor": return new[] { "_BaseColor", "_Color" };
                case "_maintex": return new[] { "_MainTex", "_BaseMap" };
                case "_basemap": return new[] { "_BaseMap", "_MainTex" };
                case "_glossiness": return new[] { "_Glossiness", "_Smoothness" };
                case "_smoothness": return new[] { "_Smoothness", "_Glossiness" };
                case "metallic": return new[] { "_Metallic" };
                case "smoothness": return new[] { "_Smoothness", "_Glossiness" };
                case "albedo": return new[] { "_BaseMap", "_MainTex" };
                default: return new[] { name };
            }
        }
    }
}
