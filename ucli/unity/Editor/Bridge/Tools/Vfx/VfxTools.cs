using System.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The `vfx.*` wire types: `particle-*`, `line-*`, `trail-*` and `vfx-*` (VFX Graph). The `vfx-*` commands answer
    /// "vfx needs com.unity.visualeffectgraph" in a project without that package (the code is compiled only with it).
    /// </summary>
    internal static class VfxTools
    {
        /// <summary>The failure a VFX Graph command gives when the package is not installed.</summary>
        public const string NeedsPackage = "vfx needs com.unity.visualeffectgraph";

        private static readonly string[] Target = { "target", "searchMethod", "componentIndex" };

        private static readonly string[] RendererCommon =
        {
            "shadowCastingMode", "receiveShadows", "lightProbeUsage", "reflectionProbeUsage", "motionVectorGenerationMode",
            "sortingOrder", "sortingLayerName", "sortingLayerID", "renderingLayerMask",
        };

        public static void Register(BridgeToolTable table)
        {
            RegisterParticles(table);
            RegisterLines(table);
            RegisterTrails(table);
            RegisterGraph(table);
        }

        private static void RegisterParticles(BridgeToolTable table)
        {
            Add(table, "particle-create", ParticleOps.Create, "position", "rotation", "scale", "playOnAwake", "looping");
            Add(table, "particle-get-info", ParticleOps.GetInfo);
            Add(table, "particle-set-main", ParticleOps.SetMain, "duration", "looping", "prewarm", "startDelay", "startLifetime", "startSpeed",
                "startSize", "startRotation", "startColor", "gravityModifier", "simulationSpace", "scalingMode", "playOnAwake", "maxParticles");
            Add(table, "particle-set-emission", ParticleOps.SetEmission, "enabled", "rateOverTime", "rateOverDistance");
            Add(table, "particle-set-shape", ParticleOps.SetShape, "enabled", "shapeType", "radius", "radiusThickness", "angle", "arc", "position", "rotation", "scale");
            Add(table, "particle-set-color-over-lifetime", ParticleOps.SetColorOverLifetime, "enabled", "color");
            Add(table, "particle-set-size-over-lifetime", ParticleOps.SetSizeOverLifetime, "enabled", "separateAxes", "size", "sizeX", "sizeY", "sizeZ");
            Add(table, "particle-set-velocity-over-lifetime", ParticleOps.SetVelocityOverLifetime, "enabled", "space", "x", "y", "z", "speedModifier");
            Add(table, "particle-set-noise", ParticleOps.SetNoise, "enabled", "strength", "frequency", "scrollSpeed", "damping", "octaveCount", "quality");
            Add(table, "particle-set-renderer", ParticleOps.SetRenderer,
                Join(new[]
                {
                    "renderMode", "sortMode", "minParticleSize", "maxParticleSize", "lengthScale", "velocityScale", "cameraVelocityScale", "normalDirection",
                    "alignment", "pivot", "flip", "allowRoll", "shadowBias", "materialPath", "material", "trailMaterialPath",
                }, RendererCommon));
            Add(table, "particle-enable-module", ParticleOps.EnableModule, "module", "enabled");
            Add(table, "particle-play", ParticleOps.Play, "withChildren");
            Add(table, "particle-stop", ParticleOps.Stop, "withChildren");
            Add(table, "particle-pause", ParticleOps.Pause, "withChildren");
            Add(table, "particle-restart", ParticleOps.Restart, "withChildren");
            Add(table, "particle-clear", ParticleOps.Clear, "withChildren");
            Add(table, "particle-add-burst", ParticleOps.AddBurst, "time", "count", "minCount", "maxCount", "cycles", "interval", "probability");
            Add(table, "particle-clear-bursts", ParticleOps.ClearBursts);
        }

        private static void RegisterLines(BridgeToolTable table)
        {
            var shapeLook = new[] { "width", "startWidth", "endWidth", "color", "startColor", "endColor" };
            Add(table, "line-get-info", LineOps.GetInfo);
            Add(table, "line-set-positions", LineOps.SetPositions, "positions");
            Add(table, "line-add-position", LineOps.AddPosition, "position");
            Add(table, "line-set-position", LineOps.SetPosition, "index", "position");
            Add(table, "line-set-width", LineOps.SetWidth, "width", "startWidth", "endWidth", "widthCurve", "widthMultiplier");
            Add(table, "line-set-color", LineOps.SetColor, "color", "startColor", "endColor", "gradient");
            Add(table, "line-set-material", LineOps.SetMaterial, "materialPath", "material");
            Add(table, "line-set-properties", LineOps.SetProperties,
                Join(new[]
                {
                    "materialPath", "material", "positions", "positionCount", "loop", "useWorldSpace", "numCornerVertices", "numCapVertices",
                    "alignment", "textureMode", "generateLightingData",
                }, RendererCommon));
            Add(table, "line-clear", LineOps.Clear);
            Add(table, "line-create-line", LineOps.CreateLine, Join(new[] { "start", "end" }, shapeLook));
            Add(table, "line-create-circle", LineOps.CreateCircle, Join(new[] { "center", "radius", "segments", "normal" }, shapeLook));
            Add(table, "line-create-arc", LineOps.CreateArc, Join(new[] { "center", "radius", "startAngle", "endAngle", "segments", "normal" }, shapeLook));
            Add(table, "line-create-bezier", LineOps.CreateBezier,
                Join(new[] { "start", "end", "controlPoint1", "control1", "controlPoint2", "control2", "segments" }, shapeLook));
        }

        private static void RegisterTrails(BridgeToolTable table)
        {
            Add(table, "trail-get-info", TrailOps.GetInfo);
            Add(table, "trail-set-time", TrailOps.SetTime, "time");
            Add(table, "trail-set-width", TrailOps.SetWidth, "width", "startWidth", "endWidth", "widthCurve", "widthMultiplier");
            Add(table, "trail-set-color", TrailOps.SetColor, "color", "startColor", "endColor", "gradient");
            Add(table, "trail-set-material", TrailOps.SetMaterial, "materialPath", "material");
            Add(table, "trail-set-properties", TrailOps.SetProperties,
                Join(new[]
                {
                    "materialPath", "material", "time", "width", "startWidth", "endWidth", "minVertexDistance", "autodestruct", "emitting",
                    "numCornerVertices", "numCapVertices", "alignment", "textureMode", "generateLightingData",
                }, RendererCommon));
            Add(table, "trail-clear", TrailOps.Clear);
            Add(table, "trail-emit", TrailOps.Emit, "position");
        }

#if UNITY_VFX_GRAPH
        private static void RegisterGraph(BridgeToolTable table)
        {
            Add(table, "vfx-create-asset", VfxGraphOps.CreateAsset, "assetName", "folderPath", "template", "overwrite");
            Add(table, "vfx-assign-asset", VfxGraphOps.AssignAsset, "assetPath");
            Add(table, "vfx-list-templates", VfxGraphOps.ListTemplates);
            Add(table, "vfx-list-assets", VfxGraphOps.ListAssets, "folder", "search");
            Add(table, "vfx-get-info", VfxGraphOps.GetInfo);
            Add(table, "vfx-set-float", VfxGraphOps.SetFloat, "parameter", "value");
            Add(table, "vfx-set-int", VfxGraphOps.SetInt, "parameter", "value");
            Add(table, "vfx-set-bool", VfxGraphOps.SetBool, "parameter", "value");
            Add(table, "vfx-set-vector2", VfxGraphOps.SetVector2, "parameter", "value");
            Add(table, "vfx-set-vector3", VfxGraphOps.SetVector3, "parameter", "value");
            Add(table, "vfx-set-vector4", VfxGraphOps.SetVector4, "parameter", "value");
            Add(table, "vfx-set-color", VfxGraphOps.SetColor, "parameter", "value");
            Add(table, "vfx-set-gradient", VfxGraphOps.SetGradient, "parameter", "gradient");
            Add(table, "vfx-set-texture", VfxGraphOps.SetTexture, "parameter", "texturePath");
            Add(table, "vfx-set-mesh", VfxGraphOps.SetMesh, "parameter", "meshPath");
            Add(table, "vfx-set-curve", VfxGraphOps.SetCurve, "parameter", "curve");
            Add(table, "vfx-send-event", VfxGraphOps.SendEvent, "eventName", "position", "velocity", "color", "size", "lifetime");
            Add(table, "vfx-play", VfxGraphOps.Play);
            Add(table, "vfx-stop", VfxGraphOps.Stop);
            Add(table, "vfx-pause", VfxGraphOps.Pause);
            Add(table, "vfx-reinit", VfxGraphOps.Reinit);
            Add(table, "vfx-set-playback-speed", VfxGraphOps.SetPlaybackSpeed, "playRate");
            Add(table, "vfx-set-seed", VfxGraphOps.SetSeed, "seed", "resetSeedOnPlay");
        }
#else
        private static void RegisterGraph(BridgeToolTable table)
        {
            foreach (var name in GraphCommands)
            {
                table.Register("vfx." + name, p => UcliToolResult.Fail(NeedsPackage), Target.Concat(GraphKeys(name)).ToArray());
            }
        }

        private static readonly string[] GraphCommands =
        {
            "vfx-create-asset", "vfx-assign-asset", "vfx-list-templates", "vfx-list-assets", "vfx-get-info", "vfx-set-float", "vfx-set-int",
            "vfx-set-bool", "vfx-set-vector2", "vfx-set-vector3", "vfx-set-vector4", "vfx-set-color", "vfx-set-gradient", "vfx-set-texture",
            "vfx-set-mesh", "vfx-set-curve", "vfx-send-event", "vfx-play", "vfx-stop", "vfx-pause", "vfx-reinit", "vfx-set-playback-speed",
            "vfx-set-seed",
        };

        /// <summary>The keys a command sends, so the manifest is the same with and without the package.</summary>
        private static string[] GraphKeys(string name)
        {
            switch (name)
            {
                case "vfx-create-asset": return new[] { "assetName", "folderPath", "template", "overwrite" };
                case "vfx-assign-asset": return new[] { "assetPath" };
                case "vfx-list-assets": return new[] { "folder", "search" };
                case "vfx-set-float": case "vfx-set-int": case "vfx-set-bool": case "vfx-set-vector2": case "vfx-set-vector3": case "vfx-set-vector4":
                case "vfx-set-color": return new[] { "parameter", "value" };
                case "vfx-set-gradient": return new[] { "parameter", "gradient" };
                case "vfx-set-texture": return new[] { "parameter", "texturePath" };
                case "vfx-set-mesh": return new[] { "parameter", "meshPath" };
                case "vfx-set-curve": return new[] { "parameter", "curve" };
                case "vfx-send-event": return new[] { "eventName", "position", "velocity", "color", "size", "lifetime" };
                case "vfx-set-playback-speed": return new[] { "playRate" };
                case "vfx-set-seed": return new[] { "seed", "resetSeedOnPlay" };
                default: return new string[0];
            }
        }
#endif

        /// <summary>Registers `vfx.&lt;command&gt;`; an exception its handler throws is the failure's text. Every command takes the target keys.</summary>
        private static void Add(BridgeToolTable table, string command, BridgeToolTable.Handler handler, params string[] keys) =>
            table.Register("vfx." + command, VfxTargets.Safe(handler), Target.Concat(keys).Distinct().ToArray());

        private static string[] Join(string[] first, string[] second) => first.Concat(second).ToArray();
    }
}
