using System;
using UnityEditor;
using UnityEditor.Build;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Build target names the commands accept, and what each target means (group, default output path).</summary>
    internal static class BuildTargets
    {
        public const string VisionOsName = "VisionOS";

        /// <summary>An empty name is the active target; false for a name that is not a known target.</summary>
        public static bool TryResolve(string name, out BuildTarget target)
        {
            if (string.IsNullOrEmpty(name))
            {
                target = EditorUserBuildSettings.activeBuildTarget;
                return true;
            }
            switch (name.ToLowerInvariant())
            {
                case "windows64": target = BuildTarget.StandaloneWindows64; return true;
                case "windows": case "windows32": target = BuildTarget.StandaloneWindows; return true;
                case "osx": case "macos": target = BuildTarget.StandaloneOSX; return true;
                case "linux64": case "linux": target = BuildTarget.StandaloneLinux64; return true;
                case "android": target = BuildTarget.Android; return true;
                case "ios": target = BuildTarget.iOS; return true;
                case "webgl": target = BuildTarget.WebGL; return true;
                case "uwp": target = BuildTarget.WSAPlayer; return true;
                case "tvos": target = BuildTarget.tvOS; return true;
                default:
                    if (TryParseDefined(name, out target)) return true;
                    target = default;
                    return false;
            }
        }

        public static BuildTargetGroup GroupOf(BuildTarget target)
        {
            switch (target)
            {
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64:
                case BuildTarget.StandaloneOSX:
                case BuildTarget.StandaloneLinux64:
                    return BuildTargetGroup.Standalone;
                case BuildTarget.iOS: return BuildTargetGroup.iOS;
                case BuildTarget.Android: return BuildTargetGroup.Android;
                case BuildTarget.WebGL: return BuildTargetGroup.WebGL;
                case BuildTarget.WSAPlayer: return BuildTargetGroup.WSA;
                case BuildTarget.tvOS: return BuildTargetGroup.tvOS;
                default:
                    return IsVisionOs(target) && Enum.TryParse(VisionOsName, true, out BuildTargetGroup vision) ? vision : BuildTargetGroup.Unknown;
            }
        }

        /// <summary>Null when the name resolves; else the error text for the name or for a target with no group.</summary>
        public static string TryResolveNamed(string name, out NamedBuildTarget named)
        {
            named = default;
            if (!TryResolve(name, out var target)) return UnknownMessage(name);
            var group = GroupOf(target);
            if (group == BuildTargetGroup.Unknown)
            {
                return IsVisionOs(target)
                    ? "VisionOS build target is available, but its BuildTargetGroup is not exposed by this Unity editor installation."
                    : $"Build target group could not be resolved for target '{target}'.";
            }
            named = NamedBuildTarget.FromBuildTargetGroup(group);
            return null;
        }

        public static string UnknownMessage(string name)
        {
            if (string.Equals(name, "visionos", StringComparison.OrdinalIgnoreCase))
            {
                return "VisionOS build target is not available in this Unity editor installation. "
                    + "Install the visionOS build support module or use a Unity version/configuration that exposes BuildTarget.VisionOS.";
            }
            var valid = "windows64, osx, linux64, android, ios, webgl, uwp, tvos";
            if (TryParseDefined(VisionOsName, out _)) valid += ", visionos";
            return $"Unknown build target: '{name}'. Valid targets: {valid}.";
        }

        public static string DefaultOutputPath(BuildTarget target, string productName, bool appBundle)
        {
            var folder = $"Builds/{target}";
            switch (target)
            {
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64: return $"{folder}/{productName}.exe";
                case BuildTarget.StandaloneOSX: return $"{folder}/{productName}.app";
                case BuildTarget.StandaloneLinux64: return $"{folder}/{productName}.x86_64";
                case BuildTarget.Android: return appBundle ? $"{folder}/{productName}.aab" : $"{folder}/{productName}.apk";
                default: return $"{folder}/{productName}";
            }
        }

        public static int Subtarget(string name) =>
            string.Equals(name, "server", StringComparison.OrdinalIgnoreCase) ? (int)StandaloneBuildSubtarget.Server : (int)StandaloneBuildSubtarget.Player;

        public static bool IsStandalone(BuildTarget target) =>
            target == BuildTarget.StandaloneWindows || target == BuildTarget.StandaloneWindows64
            || target == BuildTarget.StandaloneOSX || target == BuildTarget.StandaloneLinux64;

        private static bool IsVisionOs(BuildTarget target) => string.Equals(target.ToString(), VisionOsName, StringComparison.OrdinalIgnoreCase);

        private static bool TryParseDefined(string name, out BuildTarget target)
        {
            target = default;
            if (int.TryParse(name, out _)) return false;
            return Enum.TryParse(name, true, out target) && Enum.IsDefined(typeof(BuildTarget), target);
        }
    }
}
