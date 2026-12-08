using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`vfx line-*`: a LineRenderer's points, look and the four shapes it can be drawn as.</summary>
    internal static class LineOps
    {
        private const int DefaultCircleSegments = 32;
        private const int DefaultArcSegments = 16;
        private const int DefaultBezierSegments = 32;
        private const float DefaultArcEndAngle = 180f;

        // ---- info and points ----

        /// <summary>`target` -> position count, the positions and the renderer settings.</summary>
        public static UcliToolResult GetInfo(JObject p)
        {
            if (!VfxTargets.TryFind<LineRenderer>(p, out var line, out var failure)) return failure;
            var positions = new Vector3[line.positionCount];
            line.GetPositions(positions);
            var points = new JArray();
            foreach (var point in positions) points.Add(new JObject { ["x"] = point.x, ["y"] = point.y, ["z"] = point.z });
            var info = new JObject
            {
                ["gameObject"] = line.gameObject.name,
                ["positionCount"] = line.positionCount,
                ["positions"] = points,
                ["startWidth"] = line.startWidth,
                ["endWidth"] = line.endWidth,
                ["loop"] = line.loop,
                ["useWorldSpace"] = line.useWorldSpace,
                ["alignment"] = line.alignment.ToString(),
                ["textureMode"] = line.textureMode.ToString(),
                ["numCornerVertices"] = line.numCornerVertices,
                ["numCapVertices"] = line.numCapVertices,
                ["generateLightingData"] = line.generateLightingData,
                ["material"] = VfxRenderers.NameOrNull(line.sharedMaterial),
            };
            VfxRenderers.AddCommonInfo(info, line);
            return UcliToolResult.Ok(info);
        }

        /// <summary>`positions` (a list of `[x,y,z]`) replaces every point.</summary>
        public static UcliToolResult SetPositions(JObject p)
        {
            if (!VfxTargets.TryFind<LineRenderer>(p, out var line, out var failure)) return failure;
            VfxRenderers.EnsureMaterial(line);
            if (!(ParamReader.Structured(p, "positions") is JArray list)) return UcliToolResult.Fail("Positions array required");
            var positions = ReadPositions(list);
            Undo.RecordObject(line, "Set Line Positions");
            line.positionCount = positions.Length;
            line.SetPositions(positions);
            EditorUtility.SetDirty(line);
            return UcliToolResult.Ok(null, $"Set {positions.Length} positions");
        }

        /// <summary>`position` -> one point appended.</summary>
        public static UcliToolResult AddPosition(JObject p)
        {
            if (!VfxTargets.TryFind<LineRenderer>(p, out var line, out var failure)) return failure;
            VfxRenderers.EnsureMaterial(line);
            var position = VfxValues.Vector3Of(VfxTargets.Get(p, "position"));
            Undo.RecordObject(line, "Add Line Position");
            var index = line.positionCount;
            line.positionCount = index + 1;
            line.SetPosition(index, position);
            EditorUtility.SetDirty(line);
            return UcliToolResult.Ok(null, $"Added position at index {index}");
        }

        /// <summary>`index`, `position` -> that point moved.</summary>
        public static UcliToolResult SetPosition(JObject p)
        {
            if (!VfxTargets.TryFind<LineRenderer>(p, out var line, out var failure)) return failure;
            VfxRenderers.EnsureMaterial(line);
            var index = VfxValues.Int(VfxTargets.Get(p, "index"), -1);
            if (index < 0 || index >= line.positionCount) return UcliToolResult.Fail($"Invalid index {index}");
            var position = VfxValues.Vector3Of(VfxTargets.Get(p, "position"));
            Undo.RecordObject(line, "Set Line Position");
            line.SetPosition(index, position);
            EditorUtility.SetDirty(line);
            return UcliToolResult.Ok(null, $"Set position at index {index}");
        }

        public static UcliToolResult Clear(JObject p)
        {
            if (!VfxTargets.TryFind<LineRenderer>(p, out var line, out var failure)) return failure;
            var count = line.positionCount;
            Undo.RecordObject(line, "Clear Line");
            line.positionCount = 0;
            EditorUtility.SetDirty(line);
            return UcliToolResult.Ok(null, $"Cleared {count} positions");
        }

        // ---- look ----

        /// <summary>width, startWidth, endWidth, widthCurve, widthMultiplier.</summary>
        public static UcliToolResult SetWidth(JObject p)
        {
            if (!VfxTargets.TryFind<LineRenderer>(p, out var line, out var failure)) return failure;
            VfxRenderers.EnsureMaterial(line);
            Undo.RecordObject(line, "Set Line Width");
            var changes = new List<string>();
            VfxRenderers.ApplyWidth(p, changes, v => line.startWidth = v, v => line.endWidth = v, v => line.widthCurve = v, v => line.widthMultiplier = v);
            EditorUtility.SetDirty(line);
            return VfxTargets.Updated(changes);
        }

        /// <summary>color, startColor, endColor, gradient.</summary>
        public static UcliToolResult SetColor(JObject p)
        {
            if (!VfxTargets.TryFind<LineRenderer>(p, out var line, out var failure)) return failure;
            VfxRenderers.EnsureMaterial(line);
            Undo.RecordObject(line, "Set Line Color");
            var changes = new List<string>();
            VfxRenderers.ApplyColor(p, changes, v => line.startColor = v, v => line.endColor = v, v => line.colorGradient = v, false);
            EditorUtility.SetDirty(line);
            return VfxTargets.Updated(changes);
        }

        /// <summary>`materialPath` (else the default material).</summary>
        public static UcliToolResult SetMaterial(JObject p)
        {
            VfxTargets.TryFind<LineRenderer>(p, out var line, out _);
            return VfxRenderers.SetMaterial(line, p, "Set Line Material");
        }

        /// <summary>materialPath, positions or positionCount, loop, useWorldSpace, corner and cap vertices, alignment, textureMode, generateLightingData and the common renderer settings.</summary>
        public static UcliToolResult SetProperties(JObject p)
        {
            if (!VfxTargets.TryFind<LineRenderer>(p, out var line, out var failure)) return failure;
            VfxRenderers.EnsureMaterial(line);
            Undo.RecordObject(line, "Set Line Properties");
            var changes = new List<string>();
            var materialPath = VfxRenderers.MaterialPathOf(p);
            if (materialPath != null)
            {
                var material = VfxRenderers.FindMaterial(materialPath);
                if (material != null)
                {
                    line.sharedMaterial = material;
                    changes.Add($"material={material.name}");
                }
                else
                {
                    Debug.LogWarning($"Material not found: {materialPath}");
                }
            }
            if (VfxTargets.Get(p, "positions") != null)
            {
                if (ParamReader.Structured(p, "positions") is JArray list && list.Count > 0)
                {
                    var positions = ReadPositions(list);
                    line.positionCount = positions.Length;
                    line.SetPositions(positions);
                    changes.Add($"positions({positions.Length})");
                }
            }
            else if (VfxTargets.Get(p, "positionCount") != null)
            {
                line.positionCount = VfxValues.Int(VfxTargets.Get(p, "positionCount"));
                changes.Add("positionCount");
            }
            VfxRenderers.ApplyLineTrail(p, changes, v => line.loop = v, v => line.useWorldSpace = v, v => line.numCornerVertices = v,
                v => line.numCapVertices = v, v => line.alignment = v, v => line.textureMode = v, v => line.generateLightingData = v);
            VfxRenderers.ApplyCommon(line, p, changes);
            EditorUtility.SetDirty(line);
            return VfxTargets.Updated(changes);
        }

        // ---- shapes ----

        /// <summary>start, end, width/startWidth/endWidth, color/startColor/endColor -> a two-point line.</summary>
        public static UcliToolResult CreateLine(JObject p)
        {
            if (!VfxTargets.TryFind<LineRenderer>(p, out var line, out var failure)) return failure;
            var start = VfxValues.Vector3Of(VfxTargets.Get(p, "start"));
            var end = VfxValues.Vector3Of(VfxTargets.Get(p, "end"));
            Undo.RecordObject(line, "Create Line");
            line.positionCount = 2;
            line.SetPosition(0, start);
            line.SetPosition(1, end);
            Finish(line, p);
            return UcliToolResult.Ok(null, "Created line");
        }

        /// <summary>center, radius (1), segments (32), normal (up) -> a closed circle.</summary>
        public static UcliToolResult CreateCircle(JObject p)
        {
            if (!VfxTargets.TryFind<LineRenderer>(p, out var line, out var failure)) return failure;
            var center = VfxValues.Vector3Of(VfxTargets.Get(p, "center"));
            var radius = VfxValues.Float(VfxTargets.Get(p, "radius"), 1f);
            var segments = VfxValues.Int(VfxTargets.Get(p, "segments"), DefaultCircleSegments);
            Axes(p, out var right, out var forward);
            Undo.RecordObject(line, "Create Circle");
            line.positionCount = segments;
            line.loop = true;
            for (var i = 0; i < segments; i++)
            {
                var angle = (float)i / segments * Mathf.PI * 2f;
                line.SetPosition(i, center + (right * Mathf.Cos(angle) + forward * Mathf.Sin(angle)) * radius);
            }
            Finish(line, p);
            return UcliToolResult.Ok(null, $"Created circle with {segments} segments");
        }

        /// <summary>center, radius (1), startAngle (0), endAngle (180), segments (16), normal (up) -> an open arc.</summary>
        public static UcliToolResult CreateArc(JObject p)
        {
            if (!VfxTargets.TryFind<LineRenderer>(p, out var line, out var failure)) return failure;
            var center = VfxValues.Vector3Of(VfxTargets.Get(p, "center"));
            var radius = VfxValues.Float(VfxTargets.Get(p, "radius"), 1f);
            var startAngle = VfxValues.Float(VfxTargets.Get(p, "startAngle"), 0f) * Mathf.Deg2Rad;
            var endAngle = VfxValues.Float(VfxTargets.Get(p, "endAngle"), DefaultArcEndAngle) * Mathf.Deg2Rad;
            var segments = VfxValues.Int(VfxTargets.Get(p, "segments"), DefaultArcSegments);
            Axes(p, out var right, out var forward);
            Undo.RecordObject(line, "Create Arc");
            line.positionCount = segments + 1;
            line.loop = false;
            for (var i = 0; i <= segments; i++)
            {
                var angle = Mathf.Lerp(startAngle, endAngle, (float)i / segments);
                line.SetPosition(i, center + (right * Mathf.Cos(angle) + forward * Mathf.Sin(angle)) * radius);
            }
            Finish(line, p);
            return UcliToolResult.Ok(null, $"Created arc with {segments} segments");
        }

        /// <summary>start, end, controlPoint1 (control1), controlPoint2 (control2), segments (32) -> a cubic Bezier; without a second control point a quadratic one.</summary>
        public static UcliToolResult CreateBezier(JObject p)
        {
            if (!VfxTargets.TryFind<LineRenderer>(p, out var line, out var failure)) return failure;
            var start = VfxValues.Vector3Of(VfxTargets.Get(p, "start"));
            var end = VfxValues.Vector3Of(VfxTargets.Get(p, "end"));
            var control1 = VfxValues.Vector3Of(VfxTargets.Get(p, "controlPoint1") ?? VfxTargets.Get(p, "control1"));
            var second = VfxTargets.Get(p, "controlPoint2") ?? VfxTargets.Get(p, "control2");
            var control2 = second != null ? VfxValues.Vector3Of(second) : control1;
            var segments = VfxValues.Int(VfxTargets.Get(p, "segments"), DefaultBezierSegments);
            var quadratic = second == null;
            Undo.RecordObject(line, "Create Bezier");
            line.positionCount = segments + 1;
            line.loop = false;
            for (var i = 0; i <= segments; i++)
            {
                var t = (float)i / segments;
                var u = 1 - t;
                line.SetPosition(i, quadratic
                    ? u * u * start + 2 * u * t * control1 + t * t * end
                    : u * u * u * start + 3 * u * u * t * control1 + 3 * u * t * t * control2 + t * t * t * end);
            }
            Finish(line, p);
            return UcliToolResult.Ok(null, $"Created {(quadratic ? "quadratic" : "cubic")} Bezier");
        }

        // ---- shared ----

        /// <summary>A material for the new shape, then the optional width and color.</summary>
        private static void Finish(LineRenderer line, JObject p)
        {
            VfxRenderers.EnsureMaterial(line);
            var width = VfxTargets.Get(p, "width");
            if (width != null)
            {
                line.startWidth = VfxValues.Float(width);
                line.endWidth = VfxValues.Float(width);
            }
            var startWidth = VfxTargets.Get(p, "startWidth");
            if (startWidth != null) line.startWidth = VfxValues.Float(startWidth);
            var endWidth = VfxTargets.Get(p, "endWidth");
            if (endWidth != null) line.endWidth = VfxValues.Float(endWidth);
            var color = VfxTargets.Get(p, "color");
            if (color != null)
            {
                line.startColor = VfxValues.ColorOf(color);
                line.endColor = VfxValues.ColorOf(color);
            }
            var startColor = VfxTargets.Get(p, "startColor");
            if (startColor != null) line.startColor = VfxValues.ColorOf(startColor);
            var endColor = VfxTargets.Get(p, "endColor");
            if (endColor != null) line.endColor = VfxValues.ColorOf(endColor);
            EditorUtility.SetDirty(line);
        }

        /// <summary>Two perpendicular unit vectors spanning the plane whose normal is `normal` (up by default).</summary>
        private static void Axes(JObject p, out Vector3 right, out Vector3 forward)
        {
            var normalToken = VfxTargets.Get(p, "normal");
            var normal = normalToken != null ? VfxValues.Vector3Of(normalToken).normalized : Vector3.up;
            // Any world axis not along the normal gives a vector in the plane: forward, or up when the normal is forward.
            var reference = Vector3.Cross(normal, Vector3.forward).sqrMagnitude < 0.001f ? Vector3.up : Vector3.forward;
            right = Vector3.Cross(normal, reference).normalized;
            forward = Vector3.Cross(right, normal).normalized;
        }

        private static Vector3[] ReadPositions(JArray list)
        {
            var positions = new Vector3[list.Count];
            for (var i = 0; i < list.Count; i++) positions[i] = VfxValues.Vector3Of(list[i]);
            return positions;
        }
    }
}
