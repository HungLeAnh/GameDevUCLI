using System.Collections.Generic;
using System.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The compiler `script validate` uses: the exec compiler (CodeDom) reading a whole file.</summary>
    internal static class ScriptCompiler
    {
        public static IReadOnlyList<ScriptDiagnostic> Check(string source) =>
            ExecCompiler.CheckFile(source)
                .Select(error => new ScriptDiagnostic(error.Line, ScriptDiagnostic.Error, $"{error.ErrorNumber}: {error.ErrorText}".TrimStart(':', ' ')))
                .ToList();
    }
}
