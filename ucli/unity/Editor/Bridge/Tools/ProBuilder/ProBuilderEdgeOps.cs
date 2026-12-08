using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `pb extrude-edges|bevel-edges|bridge-edges|append-vertices-to-edge` on the `target` mesh. Edges are `edges` (vertex
    /// pairs) or `edgeIndices` into the mesh's unique edges; bridge-edges takes `edgeA` and `edgeB` pairs. One Undo step each.
    /// </summary>
    internal static class ProBuilderEdgeOps
    {
        /// <summary>`edgeIndices` / `edges`, `distance` (0.5), `asGroup` (true) -> new faces pulled out of the edges.</summary>
        public static UcliToolResult ExtrudeEdges(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var edges = ProBuilderRun.Edges(api, mesh, p);
            var distance = p.Float(0.5f, "distance");
            var asGroup = p.Bool(true, "asGroup");
            Undo.RegisterCompleteObjectUndo(mesh, "Extrude Edges");
            api.ExtrudeEdges(mesh, edges, distance, asGroup);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["edgesExtruded"] = edges.Count,
                ["distance"] = distance,
                ["faceCount"] = api.FaceCount(mesh),
            }, $"Extruded {edges.Count} edge(s) by {ProBuilderRun.Invariant(distance)}");
        });

        /// <summary>`edgeIndices` / `edges`, `amount` (0.1, 0-1) -> the edges chamfered.</summary>
        public static UcliToolResult BevelEdges(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var edges = ProBuilderRun.Edges(api, mesh, p);
            var amount = p.Float(0.1f, "amount");
            Undo.RegisterCompleteObjectUndo(mesh, "Bevel Edges");
            api.BevelEdges(mesh, edges, amount);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["edgesBeveled"] = edges.Count,
                ["amount"] = amount,
                ["faceCount"] = api.FaceCount(mesh),
            }, $"Beveled {edges.Count} edge(s) with amount {ProBuilderRun.Invariant(amount)}");
        });

        /// <summary>`edgeA`, `edgeB` (open edges as `[a,b]` / `{a,b}`), `allowNonManifold` (false) -> a face spanning them.</summary>
        public static UcliToolResult BridgeEdges(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var edgeA = p.Get("edgeA");
            var edgeB = p.Get("edgeB");
            if (edgeA == null || edgeB == null) return UcliToolResult.Fail("edgeA and edgeB parameters are required (as {a, b} vertex index pairs).");
            var a = api.NewEdge(ProBuilderParams.EdgePair(edgeA, "edgeA"));
            var b = api.NewEdge(ProBuilderParams.EdgePair(edgeB, "edgeB"));
            var allowNonManifold = p.Bool(false, "allowNonManifold", "allowNonManifoldGeometry");
            Undo.RegisterCompleteObjectUndo(mesh, "Bridge Edges");
            var created = api.Bridge(mesh, a, b, allowNonManifold);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["bridgeCreated"] = created,
                ["faceCount"] = api.FaceCount(mesh),
            }, "Bridged edges");
        });

        /// <summary>`edgeIndices` / `edges`, `count` (1) -> that many evenly spaced vertices inserted on each edge.</summary>
        public static UcliToolResult AppendVerticesToEdge(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var count = p.Int(1, "count");
            var edges = ProBuilderRun.Edges(api, mesh, p);
            Undo.RegisterCompleteObjectUndo(mesh, "Append Vertices to Edge");
            api.AppendVerticesToEdge(mesh, edges, count);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["edgesModified"] = edges.Count,
                ["pointsPerEdge"] = count,
                ["vertexCount"] = api.VertexCount(mesh),
                ["faceCount"] = api.FaceCount(mesh),
            }, $"Inserted {count} point(s) on {edges.Count} edge(s)");
        });
    }
}
