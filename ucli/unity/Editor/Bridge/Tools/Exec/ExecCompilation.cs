using System.Collections.Generic;
using System.Reflection;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The outcome of compiling one exec snippet: the loaded assembly, or the compiler's error lines.</summary>
    internal sealed class ExecCompilation
    {
        private ExecCompilation(Assembly assembly, IReadOnlyList<string> errors)
        {
            Assembly = assembly;
            Errors = errors;
        }

        public Assembly Assembly { get; }

        /// <summary>`Line n: message`, n counted from the snippet's first line; empty when it compiled.</summary>
        public IReadOnlyList<string> Errors { get; }

        public bool Succeeded => Assembly != null;

        public static ExecCompilation Compiled(Assembly assembly) => new ExecCompilation(assembly, new string[0]);

        public static ExecCompilation Failed(IReadOnlyList<string> errors) => new ExecCompilation(null, errors);
    }
}
