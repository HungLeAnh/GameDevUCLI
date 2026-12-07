using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>What one build is asked to do (a player build, or a build with a Build Profile when <see cref="ProfilePath"/> is set).</summary>
    internal sealed class BuildInvocation
    {
        public BuildTarget Target { get; set; }
        public string OutputPath { get; set; }
        public string[] Scenes { get; set; }
        public BuildOptions Options { get; set; }
        public int Subtarget { get; set; }
        public string ProfilePath { get; set; }

        /// <summary>A batch build first makes its target the active platform.</summary>
        public bool SwitchPlatform { get; set; }
    }
}
