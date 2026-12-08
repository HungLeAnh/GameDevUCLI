using System;
using System.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The source `script create` writes when no contents are given.</summary>
    internal static class ScriptTemplate
    {
        private const string Usings = "using UnityEngine;\nusing System.Collections;\n";
        private const string Behaviour = "\n    // Use this for initialization\n    void Start() {\n\n    }\n\n    // Update is called once per frame\n    void Update() {\n\n    }\n";

        /// <summary>
        /// A class named <paramref name="name"/> (in <paramref name="namespaceName"/> when given). The base class follows
        /// <paramref name="scriptType"/>: MonoBehaviour, ScriptableObject, Editor or EditorWindow; none gives a plain class
        /// with Start and Update. Lines end with `\n`, the text with one.
        /// </summary>
        public static string Default(string name, string scriptType, string namespaceName)
        {
            var usings = Usings;
            var baseClass = "";
            var body = Behaviour;
            if (Is(scriptType, "MonoBehaviour"))
            {
                baseClass = " : MonoBehaviour";
            }
            else if (Is(scriptType, "ScriptableObject"))
            {
                baseClass = " : ScriptableObject";
                body = "";
            }
            else if (Is(scriptType, "Editor") || Is(scriptType, "EditorWindow"))
            {
                usings += "using UnityEditor;\n";
                baseClass = Is(scriptType, "Editor") ? " : Editor" : " : EditorWindow";
                body = "";
            }

            var declaration = $"public class {name}{baseClass}";
            var text = usings + "\n";
            if (string.IsNullOrEmpty(namespaceName)) return (text + $"{declaration}\n{{\n{body}\n}}").Trim() + "\n";

            body = string.Join("\n", body.Split('\n').Select(line => line.Length == 0 ? line : "    " + line));
            return (text + $"namespace {namespaceName}\n{{\n    {declaration}\n    {{\n{body}\n    }}\n}}").Trim() + "\n";
        }

        private static bool Is(string scriptType, string expected) =>
            !string.IsNullOrEmpty(scriptType) && scriptType.Equals(expected, StringComparison.OrdinalIgnoreCase);
    }
}
