using System;
using UnityEditor;
using UnityEditor.Compilation;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// What the Editor did recently, for `status`: compile start/finish and domain reload times, and whether a compile
    /// is really running (<see cref="EditorApplication.isCompiling"/> stays true while an assembly reload is merely
    /// deferred). Statics reset on every domain reload, so the times are this domain's.
    /// </summary>
    [InitializeOnLoad]
    internal static class EditorActivity
    {
        private static bool _isPipelineCompiling;

        static EditorActivity()
        {
            DomainLoadedUnixMs = NowUnixMs();
            CompilationPipeline.compilationStarted += _ => OnCompilationStarted();
            CompilationPipeline.compilationFinished += _ => OnCompilationFinished();
            AssemblyReloadEvents.beforeAssemblyReload += () => BeforeDomainReloadUnixMs = NowUnixMs();
        }

        public static long DomainLoadedUnixMs { get; }

        public static long? BeforeDomainReloadUnixMs { get; private set; }

        public static long? CompileStartedUnixMs { get; private set; }

        public static long? CompileFinishedUnixMs { get; private set; }

        public static bool IsCompiling => EditorApplication.isCompiling && _isPipelineCompiling;

        public static long NowUnixMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        private static void OnCompilationStarted()
        {
            _isPipelineCompiling = true;
            CompileStartedUnixMs = NowUnixMs();
        }

        private static void OnCompilationFinished()
        {
            _isPipelineCompiling = false;
            CompileFinishedUnixMs = NowUnixMs();
        }
    }
}
