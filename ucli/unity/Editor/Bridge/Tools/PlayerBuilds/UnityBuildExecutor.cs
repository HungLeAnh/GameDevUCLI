using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The real build pipeline.</summary>
    internal sealed class UnityBuildExecutor : IBuildExecutor
    {
        public bool IsBuilding => BuildPipeline.isBuildingPlayer;

        public bool IsSupported(BuildTarget target) => BuildPipeline.IsBuildTargetSupported(BuildTargets.GroupOf(target), target);

        public bool ProfileExists(string assetPath)
        {
#if UNITY_6000_0_OR_NEWER
            return AssetDatabase.LoadAssetAtPath<UnityEditor.Build.Profile.BuildProfile>(assetPath) != null;
#else
            return false;
#endif
        }

        public BuildOutcome Build(BuildInvocation invocation)
        {
            if (invocation.SwitchPlatform && EditorUserBuildSettings.activeBuildTarget != invocation.Target)
            {
                EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargets.GroupOf(invocation.Target), invocation.Target);
            }
            BuildReport report;
#if UNITY_6000_0_OR_NEWER
            if (!string.IsNullOrEmpty(invocation.ProfilePath))
            {
                var profile = AssetDatabase.LoadAssetAtPath<UnityEditor.Build.Profile.BuildProfile>(invocation.ProfilePath);
                report = BuildPipeline.BuildPlayer(new BuildPlayerWithProfileOptions
                {
                    buildProfile = profile,
                    locationPathName = invocation.OutputPath,
                    options = invocation.Options,
                });
            }
            else
#endif
            {
                var options = new BuildPlayerOptions
                {
                    target = invocation.Target,
                    targetGroup = BuildTargets.GroupOf(invocation.Target),
                    locationPathName = invocation.OutputPath,
                    scenes = invocation.Scenes ?? EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
                    options = invocation.Options,
                };
                if (BuildTargets.IsStandalone(invocation.Target)) options.subtarget = invocation.Subtarget;
                report = BuildPipeline.BuildPlayer(options);
            }
            var summary = report.summary;
            var outcome = new BuildOutcome
            {
                Succeeded = summary.result == BuildResult.Succeeded,
                SizeMb = Math.Round(summary.totalSize / (1024.0 * 1024.0), 2),
                Errors = summary.totalErrors,
                Warnings = summary.totalWarnings,
            };
            if (!outcome.Succeeded)
            {
#if UNITY_2023_1_OR_NEWER
                outcome.Error = report.SummarizeErrors();
#else
                outcome.Error = $"Build failed with result: {summary.result}";
#endif
            }
            return outcome;
        }
    }
}
