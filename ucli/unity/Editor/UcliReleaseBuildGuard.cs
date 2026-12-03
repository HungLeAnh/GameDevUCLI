using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Ucli.Editor
{
    /// <summary>
    /// Keeps the agent out of release builds: it opens a network endpoint into the game (reflection, invoke).
    /// - Before the build: fails a non-Development build whose PlayerSettings scripting defines contain UCLI_AGENT.
    /// - After the player scripts compile (the backstop): fails a non-Development build whose compiled assemblies
    ///   include the agent's, however UCLI_AGENT got to the compiler (BuildPlayerOptions.extraScriptingDefines,
    ///   csc.rsp, ...). Unity lists those assemblies in the report as `Temp/StagingArea/Data/Managed/*.dll`.
    /// </summary>
    public sealed class UcliReleaseBuildGuard : IPreprocessBuildWithReport, IPostBuildPlayerScriptDLLs
    {
        public const string AgentDefine = "UCLI_AGENT";
        public const string AgentAssemblyFileName = "Ucli.Runtime.dll";

        public const string RefusalMessage =
            "[ucli] refusing a release build with the " + AgentDefine + " scripting define: it would ship the in-game " +
            "agent. Tick Development Build, or remove the define (ucli dev agent-define off).";

        public const string CompiledAgentRefusalMessage =
            "[ucli] refusing a release build: its compiled player scripts include Ucli.Runtime, the in-game " +
            "agent. " + AgentDefine + " reached the compiler from somewhere the pre-build check cannot see, such as " +
            "BuildPlayerOptions.extraScriptingDefines or a csc.rsp file. Tick Development Build, or remove the define there.";

        public const string UnverifiableScriptsWarning =
            "[ucli] the release-build backstop could not check the compiled player scripts: the build report lists no " +
            "managed assemblies, so a UCLI_AGENT that bypassed PlayerSettings would not be caught. Check this Unity " +
            "version's IPostBuildPlayerScriptDLLs report.";

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var defines = PlayerSettings.GetScriptingDefineSymbolsForGroup(report.summary.platformGroup);
            if (RefusesBuild(defines, report.summary.options)) throw new BuildFailedException(RefusalMessage);
        }

        public void OnPostBuildPlayerScriptDLLs(BuildReport report)
        {
            var compiledFiles = report.GetFiles().Select(file => file.path).ToList();
            if (ShipsAgentAssembly(report.summary.options, compiledFiles)) throw new BuildFailedException(CompiledAgentRefusalMessage);
            if (!IsDevelopment(report.summary.options) && !ListsCompiledScripts(compiledFiles))
                UnityEngine.Debug.LogWarning(UnverifiableScriptsWarning); // fail loud, not silent, if the report's shape changes
        }

        /// <summary>True when `scriptingDefines` (`;`-separated) contain UCLI_AGENT and the build is not a Development build.</summary>
        public static bool RefusesBuild(string scriptingDefines, BuildOptions options)
        {
            if (IsDevelopment(options) || string.IsNullOrEmpty(scriptingDefines)) return false;
            return scriptingDefines.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Any(define => define.Trim() == AgentDefine);
        }

        /// <summary>True when a non-Development build's compiled files (paths, any folder) include the agent assembly.</summary>
        public static bool ShipsAgentAssembly(BuildOptions options, IEnumerable<string> compiledFiles)
        {
            if (IsDevelopment(options)) return false;
            return compiledFiles.Any(path =>
                string.Equals(FileName(path), AgentAssemblyFileName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>True when the file list holds at least one managed assembly, i.e. it really is the compiled scripts.</summary>
        public static bool ListsCompiledScripts(IEnumerable<string> compiledFiles) =>
            compiledFiles.Any(path => FileName(path).EndsWith(".dll", StringComparison.OrdinalIgnoreCase));

        private static bool IsDevelopment(BuildOptions options) => (options & BuildOptions.Development) != 0;

        /// <summary>The last path segment, for either separator: the report uses `/`, Windows tools `\`.</summary>
        private static string FileName(string path) => Path.GetFileName(path.Replace('\\', '/'));
    }
}
