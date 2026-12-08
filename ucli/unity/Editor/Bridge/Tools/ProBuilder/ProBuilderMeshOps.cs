using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `pb get-mesh-info|validate-mesh|repair-mesh|set-pivot|center-pivot|freeze-transform` on the `target` mesh as a
    /// whole. The reads change nothing; each edit is one Undo step.
    /// </summary>
    internal static class ProBuilderMeshOps
    {
        private const int MaxFacesListed = 100;
        private const int MaxEdgesListed = 200;

        /// <summary>
        /// Counts, world bounds and renderer materials; `include` = `faces` (index, smoothing group, manual UV, world normal
        /// and center, direction label; first 100), `edges` (unique edges with world end points; first 200) or `all`.
        /// </summary>
        public static UcliToolResult Info(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var include = (p.Text("include") ?? "summary").ToLowerInvariant();
            var go = mesh.gameObject;
            var renderer = go.GetComponent<MeshRenderer>();
            var bounds = renderer != null ? renderer.bounds : new Bounds();
            var data = new JObject
            {
                ["gameObjectName"] = go.name,
                ["instanceId"] = ObjectIds.Of(go),
                ["faceCount"] = api.FaceCount(mesh),
                ["vertexCount"] = api.VertexCount(mesh),
                ["bounds"] = new JObject
                {
                    ["center"] = ProBuilderRun.Coordinates(bounds.center),
                    ["size"] = ProBuilderRun.Coordinates(bounds.size),
                },
                ["materials"] = new JArray(renderer == null ? new object[0] : renderer.sharedMaterials.Select(m => (object)(m != null ? m.name : "(none)")).ToArray()),
            };
            if (include == "faces" || include == "all") AddFaces(api, mesh, data);
            if (include == "edges" || include == "all") AddEdges(api, mesh, data);
            return UcliToolResult.Ok(data, "ProBuilder mesh info");
        });

        /// <summary>Degenerate (zero-area) triangles and vertices no face uses; `healthy` when there are neither.</summary>
        public static UcliToolResult Validate(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var positions = api.Positions(mesh);
            var faceIndexes = api.Faces(mesh).Select(api.FaceIndexes).ToList();
            var degenerate = ProBuilderGeometry.DegenerateTriangles(positions, faceIndexes);
            var unused = ProBuilderGeometry.UnusedVertices(positions.Count, faceIndexes);
            var issues = new List<string>();
            if (degenerate > 0) issues.Add($"{degenerate} degenerate triangle(s)");
            if (unused > 0) issues.Add($"{unused} unused vertex/vertices");
            return UcliToolResult.Ok(new JObject
            {
                ["healthy"] = issues.Count == 0,
                ["faceCount"] = faceIndexes.Count,
                ["vertexCount"] = positions.Count,
                ["degenerateTriangles"] = degenerate,
                ["unusedVertices"] = unused,
                ["issues"] = new JArray(issues),
            }, issues.Count == 0 ? "Mesh is clean" : $"Found {issues.Count} issue type(s)");
        });

        /// <summary>Degenerate triangles removed (ProBuilder's MeshValidation); answers how many there were.</summary>
        public static UcliToolResult Repair(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var degenerate = ProBuilderGeometry.DegenerateTriangles(api.Positions(mesh), api.Faces(mesh).Select(api.FaceIndexes).ToList());
            Undo.RegisterCompleteObjectUndo(mesh, "Repair Mesh");
            if (degenerate > 0) api.RemoveDegenerateTriangles(mesh);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["degenerateTrianglesRemoved"] = degenerate,
                ["faceCount"] = api.FaceCount(mesh),
                ["vertexCount"] = api.VertexCount(mesh),
            }, degenerate > 0 ? $"Repaired {degenerate} degenerate triangle(s)" : "No repairs needed");
        });

        /// <summary>`position` ([x,y,z], world) -> the pivot moved there; the geometry stays where it is.</summary>
        public static UcliToolResult SetPivot(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var position = p.Vector("position", "worldPosition");
            if (!position.HasValue) return UcliToolResult.Fail("position parameter is required ([x,y,z] in world space).");
            var transform = mesh.transform;
            var localDelta = transform.InverseTransformVector(position.Value - transform.position);
            Record(mesh, "Set Pivot");
            Shift(api, mesh, -localDelta);
            transform.position = position.Value;
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject { ["position"] = ProBuilderRun.Coordinates(position.Value, true) }, "Pivot set to world position");
        });

        /// <summary>The pivot moved to the middle of the mesh's bounds; the geometry stays where it is.</summary>
        public static UcliToolResult CenterPivot(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var positions = api.Positions(mesh);
            if (positions.Count == 0) return UcliToolResult.Fail("Could not read vertex positions.");
            var center = ProBuilderGeometry.BoundsCenter(positions);
            if (center.sqrMagnitude < 0.0001f)
            {
                return UcliToolResult.Ok(new JObject { ["offset"] = new JArray(0f, 0f, 0f) }, "Pivot is already centered");
            }
            Record(mesh, "Center Pivot");
            Shift(api, mesh, -center);
            mesh.transform.position += mesh.transform.TransformVector(center);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject
            {
                ["offset"] = ProBuilderRun.Coordinates(center, true),
                ["newPosition"] = ProBuilderRun.Coordinates(mesh.transform.position, true),
            }, "Pivot centered to mesh bounds center");
        });

        /// <summary>The transform's position, rotation and scale baked into the vertices; the transform is reset.</summary>
        public static UcliToolResult FreezeTransform(JObject request) => ProBuilderRun.OnMesh(request, (api, mesh, p) =>
        {
            var transform = mesh.transform;
            var world = api.Positions(mesh).Select(transform.TransformPoint).ToList();
            if (world.Count == 0) return UcliToolResult.Fail("Could not read vertex positions.");
            Record(mesh, "Freeze Transform");
            transform.position = Vector3.zero;
            transform.rotation = Quaternion.identity;
            transform.localScale = Vector3.one;
            api.SetPositions(mesh, world);
            api.Rebuild(mesh);
            return UcliToolResult.Ok(new JObject { ["vertexCount"] = world.Count }, "Transform frozen into vertex data");
        });

        private static void AddFaces(ProBuilderApi api, Component mesh, JObject data)
        {
            var faces = api.Faces(mesh);
            var positions = api.Positions(mesh);
            var transform = mesh.transform;
            var listed = new JArray();
            for (var i = 0; i < faces.Count && i < MaxFacesListed; i++)
            {
                var indexes = api.FaceIndexes(faces[i]);
                var normal = transform.rotation * ProBuilderGeometry.FaceNormal(positions, indexes);
                var localCenter = ProBuilderGeometry.FaceCenter(positions, indexes);
                var center = localCenter.HasValue ? transform.TransformPoint(localCenter.Value) : transform.position;
                listed.Add(new JObject
                {
                    ["index"] = i,
                    ["smoothingGroup"] = api.SmoothingGroup(faces[i]),
                    ["manualUV"] = api.ManualUv(faces[i]),
                    ["normal"] = ProBuilderRun.Coordinates(normal, true),
                    ["center"] = ProBuilderRun.Coordinates(center, true),
                    ["direction"] = (JToken)ProBuilderGeometry.DirectionLabel(normal) ?? JValue.CreateNull(),
                });
            }
            data["faces"] = listed;
            data["truncated"] = faces.Count > MaxFacesListed;
        }

        private static void AddEdges(ProBuilderApi api, Component mesh, JObject data)
        {
            var edges = ProBuilderRun.UniqueEdges(api, mesh);
            var positions = api.Positions(mesh);
            var transform = mesh.transform;
            var listed = new JArray();
            for (var i = 0; i < edges.Count && i < MaxEdgesListed; i++)
            {
                var (a, b) = edges[i];
                var edge = new JObject { ["index"] = i, ["vertexA"] = a, ["vertexB"] = b };
                if (a >= 0 && a < positions.Count) edge["positionA"] = ProBuilderRun.Coordinates(transform.TransformPoint(positions[a]), true);
                if (b >= 0 && b < positions.Count) edge["positionB"] = ProBuilderRun.Coordinates(transform.TransformPoint(positions[b]), true);
                listed.Add(edge);
            }
            data["edges"] = listed;
            data["edgeCount"] = edges.Count;
            data["edgesTruncated"] = edges.Count > MaxEdgesListed;
        }

        private static void Record(Component mesh, string label)
        {
            Undo.RegisterCompleteObjectUndo(mesh, label);
            Undo.RecordObject(mesh.transform, label);
        }

        private static void Shift(ProBuilderApi api, Component mesh, Vector3 by) =>
            api.SetPositions(mesh, api.Positions(mesh).Select(position => position + by).ToList());
    }
}
