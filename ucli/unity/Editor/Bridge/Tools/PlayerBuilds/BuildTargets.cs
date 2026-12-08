using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEditor.Build;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Build target names the commands accept, and what each target means (group, default output path).</summary>
    internal static class BuildTargets
    {
        public const string VisionOsName = "VisionOS";
        private const string ListedNames = "windows64, osx, linux64, android, ios, webgl, uwp, tvos";
        private const string NoVisionOs = "VisionOS build target is not available in this Unity editor installation. "
            + "Install the visionOS build support module or use a Unity version/configuration that exposes BuildTarget.VisionOS.";
        private const string NoVisionOsGroup =
            "VisionOS build target is available, but its BuildTargetGroup is not exposed by this Unity editor installation.";

        /// <summary>The short names; anything else must be a BuildTarget enum name.</summary>
        private static readonly Dictionary<string, BuildTarget> ShortNames = new Dictionary<string, BuildTarget>(StringComparer.OrdinalIgnoreCase)
        {
            { "android", BuildTarget.Android },
            { "ios", BuildTarget.iOS },
            { "tvos", BuildTarget.tvOS },
            { "webgl", BuildTarget.WebGL },
            { "uwp", BuildTarget.WSAPlayer },
            { "linux", BuildTarget.StandaloneLinux64 },
            { "linux64", BuildTarget.StandaloneLinux64 },
            { "macos", BuildTarget.StandaloneOSX },
            { "osx", BuildTarget.StandaloneOSX },
            { "windows", BuildTarget.StandaloneWindows },
            { "windows32", BuildTarget.StandaloneWindows },
            { "windows64", BuildTarget.StandaloneWindows64 },
        };

        /// <summary>The desktop players (one Standalone group, a player file with an extension, a server subtarget).</summary>
        private static readonly Dictionary<BuildTarget, string> DesktopPlayerFiles = new Dictionary<BuildTarget, string>
        {
            { BuildTarget.StandaloneLinux64, ".x86_64" },
            { BuildTarget.StandaloneOSX, ".app" },
            { BuildTarget.StandaloneWindows, ".exe" },
            { BuildTarget.StandaloneWindows64, ".exe" },
        };

        /// <summary>Every other target the short names reach has a group of its own.</summary>
        private static readonly Dictionary<BuildTarget, BuildTargetGroup> OwnGroups = new Dictionary<BuildTarget, BuildTargetGroup>
        {
            { BuildTarget.Android, BuildTargetGroup.Android },
            { BuildTarget.iOS, BuildTargetGroup.iOS },
            { BuildTarget.tvOS, BuildTargetGroup.tvOS },
            { BuildTarget.WebGL, BuildTargetGroup.WebGL },
            { BuildTarget.WSAPlayer, BuildTargetGroup.WSA },
        };

        /// <summary>An empty name is the active target; false for a name that is not a known target.</summary>
        public static bool TryResolve(string name, out BuildTarget target)
        {
            if (!string.IsNullOrEmpty(name)) return ShortNames.TryGetValue(name, out target) || TryEnumName(name, out target);
            target = EditorUserBuildSettings.activeBuildTarget;
            return true;
        }

        public static BuildTargetGroup GroupOf(BuildTarget target)
        {
            if (IsStandalone(target)) return BuildTargetGroup.Standalone;
            if (OwnGroups.TryGetValue(target, out var group)) return group;
            if (IsVisionOs(target) && Enum.TryParse(VisionOsName, true, out BuildTargetGroup vision)) return vision;
            return BuildTargetGroup.Unknown;
        }

        /// <summary>Null when the name resolves; else the error text for the name or for a target with no group.</summary>
        public static string TryResolveNamed(string name, out NamedBuildTarget named)
        {
            named = default;
            if (!TryResolve(name, out var target)) return UnknownMessage(name);
            var group = GroupOf(target);
            if (group != BuildTargetGroup.Unknown)
            {
                named = NamedBuildTarget.FromBuildTargetGroup(group);
                return null;
            }
            return IsVisionOs(target) ? NoVisionOsGroup : "Build target group could not be resolved for target '" + target + "'.";
        }

        public static string UnknownMessage(string name)
        {
            if (string.Equals(name, VisionOsName, StringComparison.OrdinalIgnoreCase)) return NoVisionOs;
            var listed = TryEnumName(VisionOsName, out _) ? ListedNames + ", visionos" : ListedNames;
            return "Unknown build target: '" + name + "'. Valid targets: " + listed + ".";
        }

        /// <summary>`Builds/&lt;target&gt;/&lt;product&gt;` plus the player file's extension, if the target has one.</summary>
        public static string DefaultOutputPath(BuildTarget target, string productName, bool appBundle)
        {
            string extension;
            if (target == BuildTarget.Android) extension = appBundle ? ".aab" : ".apk";
            else if (!DesktopPlayerFiles.TryGetValue(target, out extension)) extension = string.Empty;
            return "Builds/" + target + "/" + productName + extension;
        }

        public static int Subtarget(string name)
        {
            var server = string.Equals(name, "server", StringComparison.OrdinalIgnoreCase);
            return (int)(server ? StandaloneBuildSubtarget.Server : StandaloneBuildSubtarget.Player);
        }

        public static bool IsStandalone(BuildTarget target) => DesktopPlayerFiles.ContainsKey(target);

        private static bool IsVisionOs(BuildTarget target) => string.Equals(target.ToString(), VisionOsName, StringComparison.OrdinalIgnoreCase);

        /// <summary>A BuildTarget member's own name. A number is refused: the enum would accept any value.</summary>
        private static bool TryEnumName(string name, out BuildTarget target)
        {
            target = default;
            if (long.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) return false;
            if (!Enum.TryParse(name, true, out BuildTarget parsed) || !Enum.IsDefined(typeof(BuildTarget), parsed)) return false;
            target = parsed;
            return true;
        }
    }
}
