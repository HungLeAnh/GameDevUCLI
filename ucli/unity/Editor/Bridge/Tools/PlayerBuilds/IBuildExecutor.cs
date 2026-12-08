using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The Editor's build pipeline as the build commands use it: a seam, so tests never start a player build.</summary>
    internal interface IBuildExecutor
    {
        bool IsBuilding { get; }

        bool IsSupported(BuildTarget target);

        bool ProfileExists(string assetPath);

        /// <summary>Runs one build to its end (blocks the Editor, as BuildPipeline.BuildPlayer does).</summary>
        BuildOutcome Build(BuildInvocation invocation);
    }
}
