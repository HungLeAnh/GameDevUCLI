using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CSharp;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Compiles an exec snippet with CodeDom (<see cref="CSharpCodeProvider"/>, the compiler the Editor's Mono ships) as the
    /// body of <c>public static object Run()</c> in a class with `using` lines for System, System.Collections.Generic,
    /// System.Linq, System.Reflection, UnityEngine, UnityEditor and Ucli, referencing every assembly the Editor has loaded
    /// from disk. Error lines are numbered from the snippet's first line. A compiled snippet is kept (by its source) so
    /// running the same code again does not start the compiler.
    /// </summary>
    internal sealed class ExecCompiler
    {
        public const string CompilerName = "codedom";
        public const string ClassName = "UcliExecSnippet";
        public const string MethodName = "Run";
        private const int CachedSnippets = 32;

        private static readonly string[] Usings =
        {
            "System", "System.Collections.Generic", "System.Linq", "System.Reflection", "UnityEngine", "UnityEditor", "Ucli",
        };

        /// <summary>Lines of the wrapper above the snippet: the usings, the class line and brace, the method line and brace.</summary>
        private static readonly int LinesAboveSnippet = Usings.Length + 4;

        /// <summary>
        /// With netstandard.dll referenced, these assemblies define the same types again (the compiler does not follow type
        /// forwarding) and the compile fails with "defined multiple times"; mscorlib is referenced by the compiler anyway.
        /// </summary>
        private static readonly HashSet<string> DuplicatesOfNetStandard = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mscorlib", "System.Runtime", "System.Private.CoreLib", "System.Collections",
        };

        private readonly Dictionary<string, Assembly> _compiled = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        private readonly Queue<string> _compiledOrder = new Queue<string>();

        /// <summary>The compiler exec uses (main thread only).</summary>
        public static ExecCompiler Shared { get; } = new ExecCompiler();

        public ExecCompilation Compile(string snippet)
        {
            if (_compiled.TryGetValue(snippet, out var known)) return ExecCompilation.Compiled(known);
            var compilation = CompileSource(Wrap(snippet));
            if (compilation.Succeeded) Remember(snippet, compilation.Assembly);
            return compilation;
        }

        /// <summary>The compilable source around <paramref name="snippet"/>.</summary>
        public static string Wrap(string snippet)
        {
            var lines = Usings.Select(name => $"using {name};").ToList();
            lines.Add($"public static class {ClassName}");
            lines.Add("{");
            lines.Add($"    public static object {MethodName}()");
            lines.Add("    {");
            lines.Add(snippet);
            lines.Add("    }");
            lines.Add("}");
            return string.Join("\n", lines) + "\n";
        }

        private void Remember(string snippet, Assembly assembly)
        {
            if (_compiledOrder.Count >= CachedSnippets) _compiled.Remove(_compiledOrder.Dequeue());
            _compiled[snippet] = assembly;
            _compiledOrder.Enqueue(snippet);
        }

        /// <summary>
        /// Compiles a whole source file (not a snippet) and answers the compiler's errors with the file's own line numbers;
        /// empty when it compiles. Nothing is loaded or kept.
        /// </summary>
        public static IReadOnlyList<CompilerError> CheckFile(string source) => Build(source, false).Errors;

        private static ExecCompilation CompileSource(string source)
        {
            var build = Build(source, true);
            if (build.Errors.Count > 0) return ExecCompilation.Failed(build.Errors.Select(ErrorLine).ToList());
            return build.Assembly != null
                ? ExecCompilation.Compiled(build.Assembly)
                : ExecCompilation.Failed(new[] { "the compiler reported success but wrote no assembly" });
        }

        /// <summary>
        /// The references go through a response file: a project with many assemblies would overflow the Windows command
        /// line. The assembly is written to a temporary file and, with <paramref name="load"/>, loaded from its bytes; both
        /// files are removed.
        /// </summary>
        private static BuildOutcome Build(string source, bool load)
        {
            var stem = Path.Combine(Path.GetTempPath(), "ucli-exec-" + Guid.NewGuid().ToString("N"));
            var responseFile = stem + ".rsp";
            var output = stem + ".dll";
            try
            {
                File.WriteAllLines(responseFile, ReferencePaths().Select(path => "/r:\"" + path + "\""));
                using (var provider = new CSharpCodeProvider())
                {
                    var options = new CompilerParameters
                    {
                        GenerateExecutable = false,
                        GenerateInMemory = false,
                        OutputAssembly = output,
                        TreatWarningsAsErrors = false,
                        CompilerOptions = "@\"" + responseFile + "\"",
                    };
                    var results = provider.CompileAssemblyFromSource(options, source);
                    var errors = results.Errors.Cast<CompilerError>().Where(IsRealError).ToList();
                    if (errors.Count > 0 || !load || !File.Exists(output)) return new BuildOutcome(errors, null);
                    return new BuildOutcome(errors, Assembly.Load(File.ReadAllBytes(output)));
                }
            }
            finally
            {
                TryDelete(responseFile);
                TryDelete(output);
            }
        }

        private sealed class BuildOutcome
        {
            public BuildOutcome(List<CompilerError> errors, Assembly assembly)
            {
                Errors = errors;
                Assembly = assembly;
            }

            public List<CompilerError> Errors { get; }

            public Assembly Assembly { get; }
        }

        /// <summary>
        /// Warnings are not errors, and neither is the empty "error" (no number, no text but a byte order mark) Mono's
        /// CodeDom makes of a stray line the compiler prints on success.
        /// </summary>
        private static bool IsRealError(CompilerError error)
        {
            if (error.IsWarning) return false;
            var text = (error.ErrorText ?? "").Trim('\uFEFF', ' ', '\t', '\r', '\n');
            return !(string.IsNullOrEmpty(error.ErrorNumber) && text.Length == 0);
        }

        private static string ErrorLine(CompilerError error) =>
            $"Line {Math.Max(1, error.Line - LinesAboveSnippet)}: {error.ErrorText}";

        /// <summary>Every loaded assembly that has a file, one per name (the highest version), in a stable order.</summary>
        private static IEnumerable<string> ReferencePaths()
        {
            var byName = new Dictionary<string, KeyValuePair<Version, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var location = FileOf(assembly);
                if (location == null) continue;
                var name = assembly.GetName();
                var version = name.Version ?? new Version(0, 0);
                if (!byName.TryGetValue(name.Name, out var known) || version > known.Key)
                    byName[name.Name] = new KeyValuePair<Version, string>(version, location);
            }
            if (byName.ContainsKey("netstandard"))
            {
                foreach (var duplicate in DuplicatesOfNetStandard) byName.Remove(duplicate);
            }
            return byName.Values.Select(entry => entry.Value).OrderBy(path => path, StringComparer.OrdinalIgnoreCase);
        }

        private static string FileOf(Assembly assembly)
        {
            if (assembly.IsDynamic) return null;
            try
            {
                var location = assembly.Location;
                return string.IsNullOrEmpty(location) || !File.Exists(location) ? null : location;
            }
            catch (NotSupportedException)
            {
                return null;
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException)
            {
                // a temp file the OS still holds: harmless, the temp folder is cleaned up eventually
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
