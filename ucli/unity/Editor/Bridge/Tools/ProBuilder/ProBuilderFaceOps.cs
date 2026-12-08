using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `pb extrude-faces|delete-faces|detach-faces|flip-normals|merge-faces|subdivide|connect-elements|duplicate-and-flip|
    /// create-polygon|select-faces` on the `target` mesh. Faces are picked by `faceIndices` (every face when absent, unless
    /// the command needs them). Each edit is one Undo step.
    /// </summary>
    internal static class ProBuilderFaceOps
    {
        private const string DefaultExtrudeMethod = "FaceNormal";

        /// <summary>`faceIndices`, `distance` (0.5), `method` (FaceNormal|VertexNormal|IndividualFaces) -> the faces pushed out.</summary>
        public static UcliToolResult ExtrudeFaces(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var faces = ProBuilderRun.Faces(api, mesh, p.Ints("faceIndices"));
            var distance = p.Float(0.5f, "distance");
            var methodName = p.Text("method") ?? DefaultExtrudeMethod;
            if (!api.TryExtrudeMethod(methodName, out var method))
            {
                return UcliToolResult.Fail($"Unknown extrude method '{methodName}'. Valid: FaceNormal, VertexNormal, IndividualFaces");
            }
            Undo.RegisterCompleteObjectUndo(mesh, "Extrude Faces");
            api.ExtrudeFaces(mesh, faces, method, distance);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["facesExtruded"] = faces.Count,
                ["distance"] = distance,
                ["method"] = methodName,
                ["faceCount"] = api.FaceCount(mesh),
            }, $"Extruded {faces.Count} face(s) by {ProBuilderRun.Invariant(distance)}");
        });

        /// <summary>`faceIndices` (required) -> those faces removed.</summary>
        public static UcliToolResult DeleteFaces(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var indices = p.Ints("faceIndices");
            if (indices == null) return UcliToolResult.Fail("faceIndices parameter is required.");
            ProBuilderRun.Faces(api, mesh, indices);
            Undo.RegisterCompleteObjectUndo(mesh, "Delete Faces");
            api.DeleteFaces(mesh, indices);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["facesDeleted"] = indices.Length,
                ["faceCount"] = api.FaceCount(mesh),
            }, $"Deleted {indices.Length} face(s)");
        });

        /// <summary>`faceIndices`, `deleteSourceFaces` (false) -> the faces split off into their own vertices.</summary>
        public static UcliToolResult DetachFaces(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var faces = ProBuilderRun.Faces(api, mesh, p.Ints("faceIndices"));
            var deleteSource = p.Bool(false, "deleteSourceFaces", "deleteSource");
            Undo.RegisterCompleteObjectUndo(mesh, "Detach Faces");
            api.DetachFaces(mesh, faces, deleteSource);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["facesDetached"] = faces.Count,
                ["deleteSourceFaces"] = deleteSource,
                ["faceCount"] = api.FaceCount(mesh),
            }, $"Detached {faces.Count} face(s)");
        });

        /// <summary>`faceIndices` -> those faces' winding (and so their normals) reversed.</summary>
        public static UcliToolResult FlipNormals(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var faces = ProBuilderRun.Faces(api, mesh, p.Ints("faceIndices"));
            Undo.RegisterCompleteObjectUndo(mesh, "Flip Normals");
            foreach (var face in faces) api.ReverseFace(face);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject { ["facesFlipped"] = faces.Count }, $"Flipped normals on {faces.Count} face(s)");
        });

        /// <summary>`faceIndices` -> those faces joined into one.</summary>
        public static UcliToolResult MergeFaces(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var faces = ProBuilderRun.Faces(api, mesh, p.Ints("faceIndices"));
            Undo.RegisterCompleteObjectUndo(mesh, "Merge Faces");
            api.MergeFaces(mesh, faces);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["facesMerged"] = faces.Count,
                ["faceCount"] = api.FaceCount(mesh),
            }, $"Merged {faces.Count} face(s)");
        });

        /// <summary>`faceIndices` (every face when absent) -> each face split through its center.</summary>
        public static UcliToolResult Subdivide(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var faces = ProBuilderRun.Faces(api, mesh, p.Ints("faceIndices"));
            Undo.RegisterCompleteObjectUndo(mesh, "Subdivide");
            api.ConnectFaces(mesh, faces);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["faceCount"] = api.FaceCount(mesh),
                ["vertexCount"] = api.VertexCount(mesh),
            }, "Subdivided mesh");
        });

        /// <summary>`faceIndices`, or `edgeIndices` / `edges` -> the faces subdivided or the edges' midpoints connected.</summary>
        public static UcliToolResult ConnectElements(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var faceIndices = p.Ints("faceIndices");
            if (faceIndices == null && !p.Has("edgeIndices", "edges"))
            {
                return UcliToolResult.Fail("Either faceIndices or edgeIndices/edges parameter is required.");
            }
            if (faceIndices != null)
            {
                var faces = ProBuilderRun.Faces(api, mesh, faceIndices);
                Undo.RegisterCompleteObjectUndo(mesh, "Connect Elements");
                api.ConnectFaces(mesh, faces);
            }
            else
            {
                var edges = ProBuilderRun.Edges(api, mesh, p);
                Undo.RegisterCompleteObjectUndo(mesh, "Connect Elements");
                api.ConnectEdges(mesh, edges);
            }
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject { ["faceCount"] = api.FaceCount(mesh) }, "Connected elements");
        });

        /// <summary>`faceIndices` -> a reversed copy of each face (double-sided geometry).</summary>
        public static UcliToolResult DuplicateAndFlip(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var faces = ProBuilderRun.Faces(api, mesh, p.Ints("faceIndices"));
            Undo.RegisterCompleteObjectUndo(mesh, "Duplicate and Flip");
            api.DuplicateAndFlip(mesh, faces);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["facesDuplicated"] = faces.Count,
                ["faceCount"] = api.FaceCount(mesh),
            }, $"Duplicated and flipped {faces.Count} face(s)");
        });

        /// <summary>`vertexIndices` (required), `unordered` (true) -> a new face through existing vertices of the target mesh.</summary>
        public static UcliToolResult CreatePolygon(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var indices = p.Ints("vertexIndices");
            if (indices == null) return UcliToolResult.Fail("vertexIndices parameter is required.");
            var unordered = p.Bool(true, "unordered");
            Undo.RegisterCompleteObjectUndo(mesh, "Create Polygon");
            var created = api.CreatePolygon(mesh, indices, unordered);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["vertexCount"] = indices.Length,
                ["unordered"] = unordered,
                ["faceCreated"] = created,
                ["faceCount"] = api.FaceCount(mesh),
            }, $"Created polygon from {indices.Length} vertices");
        });

        /// <summary>
        /// Face indexes matching any of: `direction` (+ `tolerance` 0.7, world space), grown from `growFrom` (`growAngle`),
        /// flooded from `floodFrom` (`floodAngle` 15), the loop (or `ring`) through `loopFrom`. Sorted; nothing is changed.
        /// </summary>
        public static UcliToolResult SelectFaces(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var all = api.Faces(mesh);
            var selected = new SortedSet<int>();

            var directionName = p.Text("direction");
            if (!string.IsNullOrEmpty(directionName))
            {
                var direction = ProBuilderGeometry.DirectionNamed(directionName);
                if (!direction.HasValue) return UcliToolResult.Fail($"Unknown direction '{directionName}'. Valid: up/down/forward/back/left/right");
                var tolerance = p.Float(0.7f, "tolerance");
                var positions = api.Positions(mesh);
                for (var i = 0; i < all.Count; i++)
                {
                    var normal = mesh.transform.rotation * ProBuilderGeometry.FaceNormal(positions, api.FaceIndexes(all[i]));
                    if (Vector3.Dot(normal, direction.Value) > tolerance) selected.Add(i);
                }
            }
            var growFrom = p.Ints("growFrom");
            if (growFrom != null) AddFaces(selected, all, api.GrowSelection(mesh, ProBuilderRun.Faces(api, mesh, growFrom), p.Float(-1f, "growAngle")));
            var floodFrom = p.Ints("floodFrom");
            if (floodFrom != null) AddFaces(selected, all, api.FloodSelection(mesh, ProBuilderRun.Faces(api, mesh, floodFrom), p.Float(15f, "floodAngle")));
            var loopFrom = p.Ints("loopFrom");
            if (loopFrom != null) AddFaces(selected, all, api.FaceLoop(mesh, ProBuilderRun.Faces(api, mesh, loopFrom), p.Bool(false, "ring")));

            return UcliToolResult.Ok(new JObject
            {
                ["faceIndices"] = JArray.FromObject(selected.ToList()),
                ["count"] = selected.Count,
                ["totalFaces"] = all.Count,
            }, $"Selected {selected.Count} face(s)");
        });

        private static void AddFaces(SortedSet<int> selected, List<object> all, IEnumerable<object> faces)
        {
            foreach (var face in faces)
            {
                var index = all.FindIndex(candidate => ReferenceEquals(candidate, face));
                if (index >= 0) selected.Add(index);
            }
        }
    }
}
