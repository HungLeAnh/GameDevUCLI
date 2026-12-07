using System;
using System.Collections.Generic;
using System.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `script validate` and the check `script create` runs on the contents it is given. Levels: `basic` looks only at
    /// delimiters; `standard` (and `comprehensive`, `strict`) also has the compiler read the file.
    /// </summary>
    internal sealed class ScriptValidator
    {
        public const string Basic = "basic";
        public const string Standard = "standard";
        private static readonly string[] Levels = { Basic, Standard, "comprehensive", "strict" };

        private readonly Func<string, IReadOnlyList<ScriptDiagnostic>> _compile;

        /// <param name="compile">The compiler's errors for a whole source file (empty when it compiles).</param>
        public ScriptValidator(Func<string, IReadOnlyList<ScriptDiagnostic>> compile)
        {
            _compile = compile;
        }

        /// <summary>A level name, case-insensitive; anything else (and null) is `standard`.</summary>
        public static string LevelOf(string raw)
        {
            var level = raw?.Trim().ToLowerInvariant();
            return Levels.Contains(level) ? level : Standard;
        }

        public List<ScriptDiagnostic> Validate(string source, string level)
        {
            var found = new List<ScriptDiagnostic>();
            if (string.IsNullOrEmpty(source)) return found;
            if (!CSharpDelimiters.IsBalanced(source, out var line, out var expected))
            {
                var due = expected == '\0' ? "no opener" : $"'{expected}'";
                found.Add(new ScriptDiagnostic(line, ScriptDiagnostic.Error, $"Unbalanced delimiter at line {line} (expected {due})"));
                return found;
            }
            if (LevelOf(level) != Basic) found.AddRange(_compile(source));
            return found;
        }
    }
}
