using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Ucli.Editor.Bridge;

namespace Ucli.Tests
{
    /// <summary>
    /// Reads a handler's source for the param keys it reads: a call whose first argument is the params object and whose
    /// second is a string literal (`ParamReader.TextOf(p, "name")`, `TryChoice(parameters, "mode", ...)`), or an index
    /// (`p["parent"]`). Keys read through a variable, or in a helper the handler calls, are not seen.
    /// </summary>
    internal static class HandlerKeyReads
    {
        /// <summary>Calls whose second argument is an action or a default, not a key.</summary>
        private static readonly HashSet<string> NotKeyReaders = new HashSet<string> { "ConfigureStage", "Dimension", "TryPath", "Control" };

        private static readonly Regex Read = new Regex(
            @"\b(\w+)\(\s*(?:p|parameters|args|@params)\s*,\s*""([A-Za-z_][A-Za-z0-9_]*)""|\b(?:p|parameters|args|@params)\[""([A-Za-z_][A-Za-z0-9_]*)""\]",
            RegexOptions.CultureInvariant);

        private static readonly Regex TypeDeclaration = new Regex(
            @"\b(?:internal|public|private)\s+(?:(?:static|sealed|abstract|partial)\s+)*(?:class|struct)\s+(\w+)", RegexOptions.CultureInvariant);

        /// <summary>`new_name` and `newName` are one key, as ParamReader reads them.</summary>
        public static string Canon(string key) => key.Replace("_", "").ToLowerInvariant();

        public static IEnumerable<string> KeysRead(string code)
        {
            foreach (Match match in Read.Matches(code))
            {
                if (match.Groups[3].Success)
                    yield return match.Groups[3].Value;
                else if (!NotKeyReaders.Contains(match.Groups[1].Value))
                    yield return match.Groups[2].Value;
            }
        }

        /// <summary>Each type name declared in the sources -> the source declaring it (the first, when two share a name).</summary>
        public static Dictionary<string, string> SourcesByType(IEnumerable<string> sources)
        {
            var byType = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var source in sources)
            {
                foreach (Match match in TypeDeclaration.Matches(source))
                {
                    if (!byType.ContainsKey(match.Groups[1].Value)) byType[match.Groups[1].Value] = source;
                }
            }
            return byType;
        }

        /// <summary>The body of the first static method of that name taking a JObject first; null when there is none.</summary>
        public static string MethodBody(string source, string method)
        {
            var head = new Regex(@"static\s+[\w<>\[\],\s]+?\s" + Regex.Escape(method) + @"\(\s*JObject\s+@?\w+[^)]*\)\s*(=>|\{)", RegexOptions.CultureInvariant)
                .Match(source);
            if (!head.Success) return null;
            var start = head.Index + head.Length;
            if (head.Groups[1].Value == "=>")
            {
                var end = source.IndexOf(';', start);
                return end < 0 ? null : source.Substring(start, end - start);
            }
            var depth = 1;
            for (var i = start; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}' && --depth == 0) return source.Substring(start, i - start);
            }
            return null;
        }

        /// <summary>
        /// "wire type reads 'key' (Type.Method)" for each key a handler's own body reads that its entry does not register.
        /// <paramref name="scanned"/> counts the handlers whose body was found.
        /// </summary>
        public static List<string> Drift(string toolsFolder, IEnumerable<BridgeToolEntry> entries, out int scanned)
        {
            var sources = SourcesByType(Directory.GetFiles(toolsFolder, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));
            var drift = new List<string>();
            scanned = 0;
            foreach (var entry in entries)
            {
                var method = Unwrap(entry.Handler);
                if (method == null || method.DeclaringType == null || !sources.TryGetValue(method.DeclaringType.Name, out var source)) continue;
                var body = MethodBody(source, method.Name);
                if (body == null) continue;
                scanned++;
                var registered = new HashSet<string>(entry.ParamKeys.Select(Canon));
                drift.AddRange(KeysRead(body)
                    .Where(key => !registered.Contains(Canon(key)))
                    .Distinct()
                    .Select(key => $"{entry.WireType} reads '{key}' ({method.DeclaringType.Name}.{method.Name})"));
            }
            return drift;
        }

        /// <summary>
        /// The named method a handler runs: the delegate's own method, or, for a wrapper lambda (a guard, a try/catch), the
        /// method of the delegate it captured. Null for a lambda that captured none.
        /// </summary>
        public static MethodInfo Unwrap(Delegate handler)
        {
            for (var depth = 0; handler != null && depth < 4; depth++)
            {
                if (!handler.Method.Name.StartsWith("<", StringComparison.Ordinal)) return handler.Method;
                var target = handler.Target;
                handler = target?.GetType()
                    .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Select(field => field.GetValue(target))
                    .OfType<Delegate>()
                    .FirstOrDefault();
            }
            return null;
        }
    }
}
