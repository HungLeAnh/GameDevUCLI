using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`vfx trail-*`: a TrailRenderer's lifetime, look and points.</summary>
    internal static class TrailOps
    {
        private const float DefaultTime = 5f;

        /// <summary>`target` -> time, widths, emission state and the renderer settings.</summary>
        public static UcliToolResult GetInfo(JObject p)
        {
            if (!VfxTargets.TryFind<TrailRenderer>(p, out var trail, out var failure)) return failure;
            var info = new JObject
            {
                ["gameObject"] = trail.gameObject.name,
                ["time"] = trail.time,
                ["startWidth"] = trail.startWidth,
                ["endWidth"] = trail.endWidth,
                ["minVertexDistance"] = trail.minVertexDistance,
                ["emitting"] = trail.emitting,
                ["autodestruct"] = trail.autodestruct,
                ["positionCount"] = trail.positionCount,
                ["alignment"] = trail.alignment.ToString(),
                ["textureMode"] = trail.textureMode.ToString(),
                ["numCornerVertices"] = trail.numCornerVertices,
                ["numCapVertices"] = trail.numCapVertices,
                ["generateLightingData"] = trail.generateLightingData,
                ["material"] = VfxRenderers.NameOrNull(trail.sharedMaterial),
            };
            VfxRenderers.AddCommonInfo(info, trail);
            return UcliToolResult.Ok(info);
        }

        /// <summary>`time` (default 5) -> how long a trail point lives, in seconds.</summary>
        public static UcliToolResult SetTime(JObject p)
        {
            if (!VfxTargets.TryFind<TrailRenderer>(p, out var trail, out var failure)) return failure;
            VfxRenderers.EnsureMaterial(trail);
            var time = VfxValues.Float(VfxTargets.Get(p, "time"), DefaultTime);
            Undo.RecordObject(trail, "Set Trail Time");
            trail.time = time;
            EditorUtility.SetDirty(trail);
            return UcliToolResult.Ok(null, $"Set trail time to {VfxValues.Text(time)}s");
        }

        /// <summary>width, startWidth, endWidth, widthCurve, widthMultiplier.</summary>
        public static UcliToolResult SetWidth(JObject p)
        {
            if (!VfxTargets.TryFind<TrailRenderer>(p, out var trail, out var failure)) return failure;
            VfxRenderers.EnsureMaterial(trail);
            Undo.RecordObject(trail, "Set Trail Width");
            var changes = new List<string>();
            VfxRenderers.ApplyWidth(p, changes, v => trail.startWidth = v, v => trail.endWidth = v, v => trail.widthCurve = v, v => trail.widthMultiplier = v);
            EditorUtility.SetDirty(trail);
            return VfxTargets.Updated(changes);
        }

        /// <summary>color (the end fades to alpha 0), startColor, endColor, gradient.</summary>
        public static UcliToolResult SetColor(JObject p)
        {
            if (!VfxTargets.TryFind<TrailRenderer>(p, out var trail, out var failure)) return failure;
            VfxRenderers.EnsureMaterial(trail);
            Undo.RecordObject(trail, "Set Trail Color");
            var changes = new List<string>();
            VfxRenderers.ApplyColor(p, changes, v => trail.startColor = v, v => trail.endColor = v, v => trail.colorGradient = v, true);
            EditorUtility.SetDirty(trail);
            return VfxTargets.Updated(changes);
        }

        /// <summary>`materialPath` (else the default material).</summary>
        public static UcliToolResult SetMaterial(JObject p)
        {
            VfxTargets.TryFind<TrailRenderer>(p, out var trail, out _);
            return VfxRenderers.SetMaterial(trail, p, "Set Trail Material");
        }

        /// <summary>materialPath, time, widths, minVertexDistance, autodestruct, emitting, corner and cap vertices, alignment, textureMode, generateLightingData and the common renderer settings.</summary>
        public static UcliToolResult SetProperties(JObject p)
        {
            if (!VfxTargets.TryFind<TrailRenderer>(p, out var trail, out var failure)) return failure;
            VfxRenderers.EnsureMaterial(trail);
            Undo.RecordObject(trail, "Set Trail Properties");
            var changes = new List<string>();
            var materialPath = VfxRenderers.MaterialPathOf(p);
            if (materialPath != null)
            {
                var material = VfxRenderers.FindMaterial(materialPath);
                if (material != null)
                {
                    trail.sharedMaterial = material;
                    changes.Add($"material={material.name}");
                }
                else
                {
                    Debug.LogWarning($"Material not found: {materialPath}");
                }
            }
            var time = VfxTargets.Get(p, "time");
            if (time != null) { trail.time = VfxValues.Float(time); changes.Add("time"); }
            var width = VfxTargets.Get(p, "width");
            if (width != null)
            {
                trail.startWidth = VfxValues.Float(width);
                trail.endWidth = VfxValues.Float(width);
                changes.Add("width");
            }
            var startWidth = VfxTargets.Get(p, "startWidth");
            if (startWidth != null) { trail.startWidth = VfxValues.Float(startWidth); changes.Add("startWidth"); }
            var endWidth = VfxTargets.Get(p, "endWidth");
            if (endWidth != null) { trail.endWidth = VfxValues.Float(endWidth); changes.Add("endWidth"); }
            var minDistance = VfxTargets.Get(p, "minVertexDistance");
            if (minDistance != null) { trail.minVertexDistance = VfxValues.Float(minDistance); changes.Add("minVertexDistance"); }
            var autodestruct = VfxTargets.Get(p, "autodestruct");
            if (autodestruct != null) { trail.autodestruct = VfxValues.Bool(autodestruct); changes.Add("autodestruct"); }
            var emitting = VfxTargets.Get(p, "emitting");
            if (emitting != null) { trail.emitting = VfxValues.Bool(emitting); changes.Add("emitting"); }
            VfxRenderers.ApplyLineTrail(p, changes, null, null, v => trail.numCornerVertices = v, v => trail.numCapVertices = v,
                v => trail.alignment = v, v => trail.textureMode = v, v => trail.generateLightingData = v);
            VfxRenderers.ApplyCommon(trail, p, changes);
            EditorUtility.SetDirty(trail);
            return VfxTargets.Updated(changes);
        }

        public static UcliToolResult Clear(JObject p)
        {
            if (!VfxTargets.TryFind<TrailRenderer>(p, out var trail, out var failure)) return failure;
            Undo.RecordObject(trail, "Clear Trail");
            trail.Clear();
            return UcliToolResult.Ok(null, "Trail cleared");
        }

        /// <summary>`position` -> a point added to the trail.</summary>
        public static UcliToolResult Emit(JObject p)
        {
            if (!VfxTargets.TryFind<TrailRenderer>(p, out var trail, out var failure)) return failure;
            VfxRenderers.EnsureMaterial(trail);
            var position = VfxValues.Vector3Of(VfxTargets.Get(p, "position"));
            trail.AddPosition(position);
            return UcliToolResult.Ok(null, $"Emitted at ({VfxValues.Text(position.x)}, {VfxValues.Text(position.y)}, {VfxValues.Text(position.z)})");
        }
    }
}
