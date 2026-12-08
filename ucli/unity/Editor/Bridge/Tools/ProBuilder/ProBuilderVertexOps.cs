using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `pb merge-vertices|weld-vertices|split-vertices|move-vertices|insert-vertex` on the `target` mesh; vertices are
    /// picked by `vertexIndices`. One Undo step each.
    /// </summary>
    internal static class ProBuilderVertexOps
    {
        private const string IndicesRequired = "vertexIndices parameter is required.";

        /// <summary>`vertexIndices`, `collapseToFirst` (false) -> the vertices collapsed into one.</summary>
        public static UcliToolResult MergeVertices(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var indices = p.Ints("vertexIndices");
            if (indices == null) return UcliToolResult.Fail(IndicesRequired);
            var collapseToFirst = p.Bool(false, "collapseToFirst");
            Undo.RegisterCompleteObjectUndo(mesh, "Merge Vertices");
            var resultIndex = api.MergeVertices(mesh, indices, collapseToFirst);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["verticesMerged"] = indices.Length,
                ["collapseToFirst"] = collapseToFirst,
                ["resultIndex"] = resultIndex,
                ["vertexCount"] = api.VertexCount(mesh),
            }, $"Merged {indices.Length} vertices");
        });

        /// <summary>`vertexIndices`, `radius` (0.01) -> vertices closer than the radius welded together.</summary>
        public static UcliToolResult WeldVertices(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var indices = p.Ints("vertexIndices");
            if (indices == null) return UcliToolResult.Fail(IndicesRequired);
            var radius = p.Float(0.01f, "radius", "neighborRadius");
            Undo.RegisterCompleteObjectUndo(mesh, "Weld Vertices");
            var welded = api.WeldVertices(mesh, indices, radius);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["inputCount"] = indices.Length,
                ["resultCount"] = welded.Length,
                ["radius"] = radius,
                ["vertexCount"] = api.VertexCount(mesh),
            }, $"Welded vertices within radius {ProBuilderRun.Invariant(radius)}");
        });

        /// <summary>`vertexIndices` -> each shared vertex split into one vertex per face.</summary>
        public static UcliToolResult SplitVertices(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var indices = p.Ints("vertexIndices");
            if (indices == null) return UcliToolResult.Fail(IndicesRequired);
            Undo.RegisterCompleteObjectUndo(mesh, "Split Vertices");
            api.SplitVertices(mesh, indices);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["verticesSplit"] = indices.Length,
                ["vertexCount"] = api.VertexCount(mesh),
            }, $"Split {indices.Length} vertices");
        });

        /// <summary>`vertexIndices`, `offset` ([x,y,z], local space) -> those vertices moved.</summary>
        public static UcliToolResult MoveVertices(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var indices = p.Ints("vertexIndices");
            if (indices == null) return UcliToolResult.Fail(IndicesRequired);
            var offset = p.Vector("offset");
            if (!offset.HasValue) return UcliToolResult.Fail("offset parameter is required ([x,y,z]).");
            var positions = api.Positions(mesh);
            foreach (var index in indices)
            {
                if (index < 0 || index >= positions.Count) return UcliToolResult.Fail($"Vertex index {index} out of range (0-{positions.Count - 1}).");
                positions[index] += offset.Value;
            }
            Undo.RegisterCompleteObjectUndo(mesh, "Move Vertices");
            api.SetPositions(mesh, positions);
            api.Rebuild(mesh);
            var o = offset.Value;
            return UcliToolResult.Ok(new JObject
            {
                ["verticesMoved"] = indices.Length,
                ["offset"] = ProBuilderRun.Coordinates(o),
            }, $"Moved {indices.Length} vertices by ({ProBuilderRun.Invariant(o.x)}, {ProBuilderRun.Invariant(o.y)}, {ProBuilderRun.Invariant(o.z)})");
        });

        /// <summary>`point` ([x,y,z], local) on `edge` (`[a,b]` / `{a,b}`) or in face `faceIndex` -> a new vertex there.</summary>
        public static UcliToolResult InsertVertex(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var point = p.Vector("point", "position");
            if (!point.HasValue) return UcliToolResult.Fail("point parameter is required ([x,y,z] in local space).");
            var edge = p.Get("edge");
            if (edge != null)
            {
                var onEdge = api.NewEdge(ProBuilderParams.EdgePair(edge, "edge"));
                Undo.RegisterCompleteObjectUndo(mesh, "Insert Vertex");
                api.InsertVertexOnEdge(mesh, onEdge, point.Value);
            }
            else
            {
                if (!p.Has("faceIndex")) return UcliToolResult.Fail("Either edge ({a,b}) or faceIndex parameter is required.");
                var faceIndex = p.Int(0, "faceIndex");
                var faces = api.Faces(mesh);
                if (faceIndex < 0 || faceIndex >= faces.Count) return UcliToolResult.Fail($"Face index {faceIndex} out of range (0-{faces.Count - 1}).");
                Undo.RegisterCompleteObjectUndo(mesh, "Insert Vertex");
                api.InsertVertexInFace(mesh, faces[faceIndex], point.Value);
            }
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["point"] = ProBuilderRun.Coordinates(point.Value),
                ["vertexCount"] = api.VertexCount(mesh),
                ["faceCount"] = api.FaceCount(mesh),
            }, "Inserted vertex");
        });
    }
}
