using System;
using System.Collections.Generic;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;

namespace Ucli.Tests
{
    /// <summary>A build pipeline that records the builds it was asked for and never starts one.</summary>
    internal sealed class FakeBuildExecutor : IBuildExecutor
    {
        public bool IsBuilding { get; set; }
        public bool Supported { get; set; } = true;
        public bool ProfileFound { get; set; }
        public List<BuildInvocation> Builds { get; } = new List<BuildInvocation>();
        public Func<BuildInvocation, BuildOutcome> Outcome { get; set; } = _ => new BuildOutcome { Succeeded = true, SizeMb = 1.5, Warnings = 2 };

        public bool IsSupported(BuildTarget target) => Supported;

        public bool ProfileExists(string assetPath) => ProfileFound;

        public BuildOutcome Build(BuildInvocation invocation)
        {
            Builds.Add(invocation);
            return Outcome(invocation);
        }
    }
}
