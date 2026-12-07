using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`build run|status|platform|settings|scenes|profiles|batch|cancel`.</summary>
    internal static class BuildOps
    {
        public const string StatusType = "build.status";
        public const string DefaultBatchFolder = "Builds";
        private const string AlreadyBuilding = "A build is already in progress.";

        /// <summary>`target`, `subtarget`, `output_path`, `scenes`, `development`, `scripting_backend`, `profile`, `options` -> a build job (pending).</summary>
        public static UcliToolResult Run(JObject p)
        {
            var executor = BuildRunner.Executor;
            if (executor.IsBuilding) return UcliToolResult.Fail(AlreadyBuilding);
            var targetName = ParamReader.TextOf(p, "target");
            if (!BuildTargets.TryResolve(targetName, out var target)) return UcliToolResult.Fail(BuildTargets.UnknownMessage(targetName));
            if (!executor.IsSupported(target)) return UcliToolResult.Fail($"Platform '{target}' is not installed. Install it via Unity Hub.");

            var output = ParamReader.TextOf(p, "output_path") ?? BuildTargets.DefaultOutputPath(target, PlayerSettings.productName, EditorUserBuildSettings.buildAppBundle);
            var scenes = ParamReader.Strings(p, "scenes");
            var optionNames = ParamReader.Strings(p, "options");
            var development = ParamReader.FlagOf(p, "development") == true;
            var backend = ParamReader.TextOf(p, "scripting_backend");
            if (!string.IsNullOrEmpty(backend))
            {
                var failure = BuildSettingProperties.SetBackend(BuildTargetNamed(target), backend, $"Unknown scripting_backend '{backend}'. Valid: mono, il2cpp");
                if (failure != null) return UcliToolResult.Fail(failure);
            }

            var profile = ParamReader.TextOf(p, "profile");
            var invocation = new BuildInvocation
            {
                Target = target,
                OutputPath = output,
                Scenes = scenes.Length == 0 ? null : scenes,
                Options = BuildOptionNames.Parse(optionNames, development),
                Subtarget = BuildTargets.Subtarget(ParamReader.TextOf(p, "subtarget")),
            };
#if UNITY_6000_0_OR_NEWER
            if (!string.IsNullOrEmpty(profile))
            {
                if (!executor.ProfileExists(profile)) return UcliToolResult.Fail($"Build profile not found at: {profile}");
                invocation.ProfilePath = profile;
                invocation.Target = EditorUserBuildSettings.activeBuildTarget;
                return BuildRunner.Schedule(new BuildJob(BuildJobStore.NewJobId(), invocation.Target, output), invocation, "Profile build");
            }
#else
            if (!string.IsNullOrEmpty(profile)) Debug.LogWarning($"Build Profile param ignored - requires Unity 6+. Current: {Application.unityVersion}");
#endif
            return BuildRunner.Schedule(new BuildJob(BuildJobStore.NewJobId(), target, output), invocation, "Build");
        }

        /// <summary>`job_id` (or the latest job) -> the job; pending while it is queued or building.</summary>
        public static UcliToolResult Status(JObject p)
        {
            var jobId = ParamReader.TextOf(p, "job_id");
            if (string.IsNullOrEmpty(jobId))
            {
                var last = BuildJobStore.LastCompleted;
                if (last != null && last.IsActive) return BuildPending(last);
                if (last != null) return UcliToolResult.Ok(last.ToStatus(), "Last completed build.");
#if UNITY_6000_0_OR_NEWER
                var report = UnityEditor.Build.Reporting.BuildReport.GetLatestReport();
                if (report != null)
                {
                    var summary = report.summary;
                    return UcliToolResult.Ok(new JObject
                    {
                        ["result"] = summary.result.ToString().ToLowerInvariant(),
                        ["platform"] = summary.platform.ToString(),
                        ["output_path"] = summary.outputPath,
                        ["total_size_mb"] = new JValue(Math.Round(summary.totalSize / (1024.0 * 1024.0), 2)),
                        ["duration_seconds"] = new JValue(summary.totalTime.TotalSeconds),
                        ["errors"] = summary.totalErrors,
                        ["warnings"] = summary.totalWarnings,
                    }, "Last build report from Unity.");
                }
#endif
                return UcliToolResult.Fail("No build jobs found.");
            }
            var batch = BuildJobStore.Batch(jobId);
            if (batch != null)
            {
                if (batch.IsActive)
                {
                    return UcliToolResult.Pending(batch.JobId, StatusType, BuildRunner.BatchIntervalS, batch.ToStatus(), $"Batch {batch.State}.");
                }
                return UcliToolResult.Ok(batch.ToStatus(), $"Batch {batch.State}.");
            }
            var job = BuildJobStore.Build(jobId);
            if (job == null) return UcliToolResult.Fail($"No job found with ID: {jobId}");
            return job.IsActive ? BuildPending(job) : UcliToolResult.Ok(job.ToStatus(), $"Build {job.State}.");
        }

        /// <summary>`target`, `subtarget`: with no target, the active platform; else switch to it.</summary>
        public static UcliToolResult Platform(JObject p)
        {
            var targetName = ParamReader.TextOf(p, "target");
            if (string.IsNullOrEmpty(targetName))
            {
                var active = EditorUserBuildSettings.activeBuildTarget;
                return UcliToolResult.Ok(new JObject
                {
                    ["target"] = active.ToString(),
                    ["target_group"] = BuildTargets.GroupOf(active).ToString(),
                    ["subtarget"] = EditorUserBuildSettings.standaloneBuildSubtarget.ToString(),
                }, "Current platform.");
            }
            if (!BuildTargets.TryResolve(targetName, out var target)) return UcliToolResult.Fail(BuildTargets.UnknownMessage(targetName));
            if (!BuildRunner.Executor.IsSupported(target)) return UcliToolResult.Fail($"Platform '{target}' is not installed. Install it via Unity Hub.");
            if (EditorUserBuildSettings.activeBuildTarget == target)
            {
                return UcliToolResult.Ok(new JObject { ["target"] = target.ToString() }, "Already on this platform.");
            }
            var previous = EditorUserBuildSettings.activeBuildTarget.ToString();
            var subtarget = ParamReader.TextOf(p, "subtarget")?.ToLowerInvariant();
            if (subtarget == "server") EditorUserBuildSettings.standaloneBuildSubtarget = StandaloneBuildSubtarget.Server;
            else if (subtarget == "player") EditorUserBuildSettings.standaloneBuildSubtarget = StandaloneBuildSubtarget.Player;
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargets.GroupOf(target), target);
            return UcliToolResult.Ok(new JObject { ["target"] = target.ToString(), ["previous"] = previous }, $"Switched to {target}. Assets reimported for new platform.");
        }

        /// <summary>`property`, `target`, `value`: read a player setting, or set it when a value is given.</summary>
        public static UcliToolResult Settings(JObject p)
        {
            var property = ParamReader.TextOf(p, "property");
            if (string.IsNullOrEmpty(property)) return UcliToolResult.Fail("Required parameter 'property' is missing or empty.");
            property = property.ToLowerInvariant();
            var failure = BuildTargets.TryResolveNamed(ParamReader.TextOf(p, "target"), out var named);
            if (failure != null) return UcliToolResult.Fail(failure);
            var value = ParamReader.TextOf(p, "value");
            if (string.IsNullOrEmpty(value))
            {
                var read = BuildSettingProperties.Read(property, named);
                return read == null
                    ? UcliToolResult.Fail($"Unknown property '{property}'. Valid: {BuildSettingProperties.Valid}")
                    : UcliToolResult.Ok(read, $"Read {property}.");
            }
            var error = BuildSettingProperties.Write(property, value, named);
            return error != null ? UcliToolResult.Fail(error) : UcliToolResult.Ok(BuildSettingProperties.Read(property, named), $"Set {property} = {value}.");
        }

        /// <summary>`scenes`: with none, the build settings scene list; else replace it (paths, or `{path, enabled}` objects).</summary>
        public static UcliToolResult Scenes(JObject p)
        {
            var raw = ParamReader.Token(p, "scenes");
            if (raw == null)
            {
                var scenes = new JArray(EditorBuildSettings.scenes.Select(scene => new JObject
                {
                    ["path"] = scene.path,
                    ["enabled"] = scene.enabled,
                    ["guid"] = scene.guid.ToString(),
                }));
                return UcliToolResult.Ok(new JObject { ["scenes"] = scenes }, $"Build scenes ({scenes.Count}).");
            }
            if (raw.Type == JTokenType.String)
            {
                var text = raw.ToString();
                try
                {
                    raw = JArray.Parse(text);
                }
                catch (Exception)
                {
                    var paths = text.Split(',').Select(part => part.Trim()).Where(part => part.Length > 0).ToArray();
                    if (paths.Length == 0) return UcliToolResult.Fail("'scenes' string contained no valid paths.");
                    return SetScenes(paths.Select(path => new EditorBuildSettingsScene(path, true)).ToArray());
                }
            }
            if (!(raw is JArray list)) return UcliToolResult.Fail("'scenes' must be an array of scene paths or {path, enabled} objects.");
            var next = new List<EditorBuildSettingsScene>();
            foreach (var item in list)
            {
                if (item.Type == JTokenType.String)
                {
                    next.Add(new EditorBuildSettingsScene(item.ToString(), true));
                    continue;
                }
                var path = item["path"]?.ToString();
                if (string.IsNullOrEmpty(path)) return UcliToolResult.Fail("Each scene must have a 'path' field.");
                next.Add(new EditorBuildSettingsScene(path, item["enabled"]?.Value<bool>() ?? true));
            }
            return SetScenes(next.ToArray());
        }

        /// <summary>`profile`, `activate`: Build Profiles (Unity 6+): list them, show one, or make one active.</summary>
        public static UcliToolResult Profiles(JObject p)
        {
#if UNITY_6000_0_OR_NEWER
            var path = ParamReader.TextOf(p, "profile");
            if (string.IsNullOrEmpty(path))
            {
                var found = new JArray(AssetDatabase.FindAssets("t:BuildProfile").Select(guid =>
                {
                    var assetPath = AssetDatabase.GUIDToAssetPath(guid);
                    return new JObject { ["path"] = assetPath, ["name"] = Path.GetFileNameWithoutExtension(assetPath) };
                }));
                var active = UnityEditor.Build.Profile.BuildProfile.GetActiveBuildProfile();
                return UcliToolResult.Ok(new JObject
                {
                    ["profiles"] = found,
                    ["active_profile"] = active != null ? new JValue(AssetDatabase.GetAssetPath(active)) : JValue.CreateNull(),
                }, $"Found {found.Count} build profiles.");
            }
            var profile = AssetDatabase.LoadAssetAtPath<UnityEditor.Build.Profile.BuildProfile>(path);
            if (profile == null) return UcliToolResult.Fail($"Build profile not found at: {path}");
            if (ParamReader.FlagOf(p, "activate") == true)
            {
                UnityEditor.Build.Profile.BuildProfile.SetActiveBuildProfile(profile);
                return UcliToolResult.Ok(new JObject { ["profile"] = path, ["activated"] = true }, $"Activated build profile: {path}");
            }
            return UcliToolResult.Ok(new JObject { ["profile"] = path, ["scenes"] = new JArray(profile.scenes.Select(scene => scene.path)) }, $"Profile: {path}");
#else
            return UcliToolResult.Fail($"Build Profiles require Unity 6 (6000.0+). Current version: {Application.unityVersion}");
#endif
        }

        /// <summary>`targets` or `profiles`, `output_dir`, `development`, `options` -> builds run one after another (pending).</summary>
        public static UcliToolResult Batch(JObject p)
        {
            var executor = BuildRunner.Executor;
            if (executor.IsBuilding) return UcliToolResult.Fail(AlreadyBuilding);
            var targets = ParamReader.Strings(p, "targets");
            var profiles = ParamReader.Strings(p, "profiles");
            var folder = ParamReader.TextOf(p, "output_dir") ?? DefaultBatchFolder;
            var options = BuildOptionNames.Parse(ParamReader.Strings(p, "options"), ParamReader.FlagOf(p, "development") == true);
            if (targets.Length == 0 && profiles.Length == 0) return UcliToolResult.Fail("'targets' or 'profiles' is required for batch builds.");
            if (targets.Length > 0 && profiles.Length > 0) return UcliToolResult.Fail("Provide 'targets' or 'profiles', not both.");

            var batch = new BatchJob(BuildJobStore.NewBatchId());
            if (targets.Length > 0)
            {
                foreach (var name in targets)
                {
                    if (!BuildTargets.TryResolve(name, out var target)) return UcliToolResult.Fail(BuildTargets.UnknownMessage(name));
                    if (!executor.IsSupported(target)) return UcliToolResult.Fail($"Platform '{target}' is not installed. Install it via Unity Hub.");
                    var fallback = BuildTargets.DefaultOutputPath(target, PlayerSettings.productName, EditorUserBuildSettings.buildAppBundle);
                    var path = fallback.StartsWith("Builds/") ? $"{folder}/{fallback.Substring(7)}" : $"{folder}/{fallback}";
                    batch.Children.Add(new BuildJob(BuildJobStore.NewJobId(), target, path));
                }
                return BuildRunner.ScheduleBatch(batch, child => new BuildInvocation
                {
                    Target = child.Target,
                    OutputPath = child.OutputPath,
                    Options = options,
                    Subtarget = (int)StandaloneBuildSubtarget.Player,
                    SwitchPlatform = true,
                });
            }
#if UNITY_6000_0_OR_NEWER
            foreach (var profile in profiles)
            {
                if (!executor.ProfileExists(profile)) return UcliToolResult.Fail($"Profile not found: {profile}");
            }
            var active = EditorUserBuildSettings.activeBuildTarget;
            foreach (var profile in profiles)
            {
                var path = $"{folder}/{Path.GetFileNameWithoutExtension(profile)}/{PlayerSettings.productName}";
                batch.Children.Add(new BuildJob(BuildJobStore.NewJobId(), active, path));
            }
            return BuildRunner.ScheduleBatch(batch, child => new BuildInvocation
            {
                Target = child.Target,
                OutputPath = child.OutputPath,
                Options = options,
                ProfilePath = profiles[batch.Children.IndexOf(child)],
            });
#else
            return UcliToolResult.Fail($"Profile-based batch requires Unity 6+. Current: {Application.unityVersion}");
#endif
        }

        /// <summary>`job_id`: stops a batch after its current build, or drops a build that has not started; a running build cannot be stopped.</summary>
        public static UcliToolResult Cancel(JObject p)
        {
            var jobId = ParamReader.TextOf(p, "job_id");
            if (string.IsNullOrEmpty(jobId)) return UcliToolResult.Fail("Required parameter 'job_id' is missing or empty.");
            var batch = BuildJobStore.Batch(jobId);
            if (batch != null)
            {
                if (batch.State != BuildJobState.Building) return UcliToolResult.Fail($"Batch is already {batch.State}.");
                batch.State = BuildJobState.Cancelled;
                return UcliToolResult.Ok(new JObject { ["job_id"] = jobId, ["state"] = "cancelled" },
                    "Batch cancelled. The current build will finish but no more builds will start.");
            }
            var job = BuildJobStore.Build(jobId);
            if (job == null) return UcliToolResult.Fail($"No job found with ID: {jobId}");
            if (job.State == BuildJobState.Pending)
            {
                job.State = BuildJobState.Cancelled;
                job.CompletedAt = DateTime.UtcNow;
                return UcliToolResult.Ok(new JObject { ["job_id"] = jobId, ["state"] = "cancelled" }, "Build cancelled before it started.");
            }
            if (job.State == BuildJobState.Building)
            {
                return UcliToolResult.Fail("Cannot cancel a single build in progress. BuildPipeline.BuildPlayer is synchronous and blocks the editor until completion.");
            }
            return UcliToolResult.Fail($"Build is already {job.State}.");
        }

        private static UcliToolResult BuildPending(BuildJob job) =>
            UcliToolResult.Pending(job.JobId, StatusType, BuildRunner.SingleIntervalS, job.ToStatus(), $"Build {job.State.ToString().ToLowerInvariant()}...");

        private static UcliToolResult SetScenes(EditorBuildSettingsScene[] scenes)
        {
            EditorBuildSettings.scenes = scenes;
            return UcliToolResult.Ok(new JObject
            {
                ["scenes"] = new JArray(scenes.Select(scene => new JObject { ["path"] = scene.path, ["enabled"] = scene.enabled })),
            }, $"Updated build scenes ({scenes.Length}).");
        }

        private static UnityEditor.Build.NamedBuildTarget BuildTargetNamed(BuildTarget target) =>
            UnityEditor.Build.NamedBuildTarget.FromBuildTargetGroup(BuildTargets.GroupOf(target));
    }
}
