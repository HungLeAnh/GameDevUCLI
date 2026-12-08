using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `pb set-face-material|set-face-color|set-face-uvs|set-smoothing|auto-smooth` on the `target` mesh's faces
    /// (`faceIndices`, every face when absent unless required). One Undo step each.
    /// </summary>
    internal static class ProBuilderSurfaceOps
    {
        private static readonly string[] VertexColorShaders = { "ProBuilder/Standard Vertex Color", "ProBuilder/Diffuse Vertex Color", "Sprites/Default" };

        /// <summary>`faceIndices`, `materialPath` -> the faces drawn with that material (unused renderer slots are dropped).</summary>
        public static UcliToolResult SetFaceMaterial(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var faces = ProBuilderRun.Faces(api, mesh, p.Ints("faceIndices"));
            var materialPath = p.Text("materialPath");
            if (string.IsNullOrEmpty(materialPath)) return UcliToolResult.Fail("materialPath parameter is required.");
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null) return UcliToolResult.Fail($"Material not found at path: {materialPath}");

            var renderer = mesh.GetComponent<MeshRenderer>();
            Undo.RegisterCompleteObjectUndo(mesh, "Set Face Material");
            if (renderer != null) Undo.RecordObject(renderer, "Set Face Material");
            api.SetMaterial(mesh, faces, material);
            if (renderer != null) DropUnusedSlots(api, mesh, renderer, material);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["facesModified"] = faces.Count,
                ["materialPath"] = materialPath,
            }, $"Set material on {faces.Count} face(s)");
        });

        /// <summary>
        /// `faceIndices`, `color` ([r,g,b,a]) -> the faces' vertex colors. A renderer on a Standard shader then gets a new
        /// vertex-color material so the color shows (`skipMaterialSwap` keeps the material).
        /// </summary>
        public static UcliToolResult SetFaceColor(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var faces = ProBuilderRun.Faces(api, mesh, p.Ints("faceIndices"));
            var colorToken = p.Get("color");
            if (colorToken == null) return UcliToolResult.Fail("color parameter is required ([r,g,b,a]).");
            if (!ColorParsing.TryParse(colorToken, out var color, out var error)) return UcliToolResult.Fail($"color: {error}");

            Undo.RegisterCompleteObjectUndo(mesh, "Set Face Color");
            foreach (var face in faces) api.SetFaceColor(mesh, face, color);
            api.Rebuild(mesh);
            if (!p.Bool(false, "skipMaterialSwap")) ShowVertexColors(mesh.GetComponent<Renderer>());
            return UcliToolResult.Ok(new JObject
            {
                ["facesModified"] = faces.Count,
                ["color"] = new JArray(color.r, color.g, color.b, color.a),
            }, $"Set color on {faces.Count} face(s)");
        });

        /// <summary>`faceIndices`, `scale` ([u,v] or [s]), `offset` ([u,v]), `rotation`, `flipU`, `flipV` -> the faces' auto-UV settings.</summary>
        public static UcliToolResult SetFaceUvs(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var faces = ProBuilderRun.Faces(api, mesh, p.Ints("faceIndices"));
            var scale = p.Floats("scale");
            var offset = p.Floats("offset");
            Vector2? scaleUv = scale == null ? (Vector2?)null : new Vector2(scale[0], scale.Length > 1 ? scale[1] : scale[0]);
            Vector2? offsetUv = offset == null ? (Vector2?)null : new Vector2(offset[0], offset.Length > 1 ? offset[1] : 0f);
            float? rotation = p.Has("rotation") ? p.Float(0f, "rotation") : (float?)null;
            bool? flipU = p.Has("flipU") ? p.Bool(false, "flipU") : (bool?)null;
            bool? flipV = p.Has("flipV") ? p.Bool(false, "flipV") : (bool?)null;

            Undo.RegisterCompleteObjectUndo(mesh, "Set Face UVs");
            foreach (var face in faces) api.SetUv(face, scaleUv, offsetUv, rotation, flipU, flipV);
            api.RefreshUv(mesh);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject { ["facesModified"] = faces.Count }, $"Set UV parameters on {faces.Count} face(s)");
        });

        /// <summary>`faceIndices` (required), `smoothingGroup` (0 = hard) -> the faces put in that smoothing group.</summary>
        public static UcliToolResult SetSmoothing(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var indices = p.Ints("faceIndices");
            if (indices == null) return UcliToolResult.Fail("faceIndices parameter is required.");
            var group = p.Int(0, "smoothingGroup");
            var faces = ProBuilderRun.Faces(api, mesh, indices);
            Undo.RegisterCompleteObjectUndo(mesh, "Set Smoothing Groups");
            foreach (var face in faces) api.SetSmoothingGroup(face, group);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["facesModified"] = faces.Count,
                ["smoothingGroup"] = group,
            }, $"Set smoothing group {group} on {faces.Count} face(s)");
        });

        /// <summary>`angleThreshold` (30), `faceIndices` (every face when absent) -> smoothing groups from the angles between faces.</summary>
        public static UcliToolResult AutoSmooth(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var angle = p.Float(30f, "angleThreshold");
            var faces = ProBuilderRun.Faces(api, mesh, p.Ints("faceIndices"));
            var faceCount = api.FaceCount(mesh);
            Undo.RegisterCompleteObjectUndo(mesh, "Auto Smooth");
            api.ApplySmoothingGroups(mesh, faces, angle);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["angleThreshold"] = angle,
                ["faceCount"] = faceCount,
            }, $"Auto-smoothed with angle threshold {ProBuilderRun.Invariant(angle)}°");
        });

        /// <summary>
        /// ProBuilder's SetMaterial adds the material as a new renderer slot but never removes a slot no face uses any more,
        /// which leaves more materials than submeshes: keep only the used slots, renumbering the faces' submesh indexes.
        /// </summary>
        private static void DropUnusedSlots(ProBuilderApi api, Component mesh, MeshRenderer renderer, Material added)
        {
            var faces = api.Faces(mesh);
            var materials = renderer.sharedMaterials;
            var used = new SortedSet<int>(faces.Select(api.SubmeshIndex));
            if (used.Count >= materials.Length) return;
            var slot = new Dictionary<int, int>();
            var kept = new List<Material>();
            foreach (var index in used)
            {
                slot[index] = kept.Count;
                kept.Add(index < materials.Length ? materials[index] : added);
            }
            foreach (var face in faces)
            {
                var index = api.SubmeshIndex(face);
                if (slot[index] != index) api.SetSubmeshIndex(face, slot[index]);
            }
            renderer.sharedMaterials = kept.ToArray();
        }

        private static void ShowVertexColors(Renderer renderer)
        {
            if (renderer == null || renderer.sharedMaterial == null || !renderer.sharedMaterial.shader.name.Contains("Standard")) return;
            var shader = VertexColorShaders.Select(Shader.Find).FirstOrDefault(found => found != null);
            if (shader == null) return;
            Undo.RecordObject(renderer, "Set Face Color");
            renderer.sharedMaterial = new Material(shader);
        }
    }
}
