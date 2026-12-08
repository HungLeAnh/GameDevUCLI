using System;
using UnityEngine.Rendering;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The render pipelines `gfx` tells apart. The names are the `pipeline` values of `gfx pipeline-get-info`.</summary>
    public enum PipelineKind
    {
        BuiltIn,
        Universal,
        HighDefinition,
        Custom,
    }

    /// <summary>
    /// Which render pipeline the project runs, and the gate for the commands that need one: volumes need URP or HDRP,
    /// renderer features need URP. A command run on a pipeline that lacks the feature answers `not supported on
    /// &lt;pipeline&gt;`; a pipeline whose package types are missing answers `gfx needs &lt;package&gt;`.
    /// </summary>
    internal static class RenderPipelines
    {
        public const string CorePackage = "com.unity.render-pipelines.core";
        public const string UniversalPackage = "com.unity.render-pipelines.universal";

        /// <summary>The pipeline of the active quality level (the graphics settings' asset when the level has none).</summary>
        public static PipelineKind Active => KindOf(GraphicsSettings.currentRenderPipeline?.GetType().FullName);

        /// <summary>The pipeline a pipeline asset type belongs to; null or empty = no asset = Built-in.</summary>
        public static PipelineKind KindOf(string assetTypeFullName)
        {
            if (string.IsNullOrEmpty(assetTypeFullName)) return PipelineKind.BuiltIn;
            if (Mentions(assetTypeFullName, "HighDefinition") || Mentions(assetTypeFullName, "HDRP")) return PipelineKind.HighDefinition;
            if (Mentions(assetTypeFullName, "Universal") || Mentions(assetTypeFullName, "URP")) return PipelineKind.Universal;
            return PipelineKind.Custom;
        }

        public static string DisplayName(PipelineKind kind)
        {
            switch (kind)
            {
                case PipelineKind.BuiltIn: return "Built-in";
                case PipelineKind.Universal: return "Universal (URP)";
                case PipelineKind.HighDefinition: return "High Definition (HDRP)";
                default: return "Custom";
            }
        }

        /// <summary>The refusal of a command the active pipeline cannot serve.</summary>
        public static UcliToolResult NotSupported(string command, string needs) =>
            UcliToolResult.Fail($"{command}: not supported on {DisplayName(Active)} ({needs}).");

        /// <summary>The refusal of a command whose optional package (or its types) is not in the project.</summary>
        public static UcliToolResult NeedsPackage(string package) => UcliToolResult.Fail($"gfx needs {package}");

        private static bool Mentions(string text, string word) => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
