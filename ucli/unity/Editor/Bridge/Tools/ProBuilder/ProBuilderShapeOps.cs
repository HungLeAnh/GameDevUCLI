using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `pb create-shape|create-poly-shape|convert-to-probuilder|combine-meshes|merge-objects`: whole ProBuilder meshes made,
    /// converted or joined. Every change is one Undo step.
    /// </summary>
    internal static class ProBuilderShapeOps
    {
        /// <summary>`shapeType` (+ `name`, `position`, `rotation`, dimensions) -> a new ProBuilder shape at the pivot's center.</summary>
        public static UcliToolResult CreateShape(JObject request) => ProBuilderRun.WithApi(request, (api, p) =>
        {
            var shapeType = p.Text("shapeType");
            if (string.IsNullOrEmpty(shapeType)) return UcliToolResult.Fail("shapeType parameter is required.");
            var name = p.Text("name");
            var position = p.Vector("position");
            var rotation = p.Vector("rotation");
            var plan = ProBuilderShapes.Plan(shapeType, p);

            Undo.IncrementCurrentGroup();
            Component mesh;
            if (plan != null) mesh = api.Generate(plan);
            else if (!api.TryCreateDefaultShape(shapeType, out mesh))
            {
                return UcliToolResult.Fail($"Unknown shape type '{shapeType}'. Valid types: {string.Join(", ", api.ShapeTypeNames)}");
            }
            if (mesh == null) return UcliToolResult.Fail($"Failed to create ProBuilder shape '{shapeType}'.");

            var go = mesh.gameObject;
            Undo.RegisterCreatedObjectUndo(go, $"Create ProBuilder {shapeType}");
            if (!string.IsNullOrEmpty(name)) go.name = name;
            if (position.HasValue) go.transform.position = position.Value;
            if (rotation.HasValue) go.transform.eulerAngles = rotation.Value;
            GiveDefaultMaterial(api, go);
            api.Rebuild(mesh);

            return UcliToolResult.Ok(new JObject
            {
                ["gameObjectName"] = go.name,
                ["instanceId"] = ObjectIds.Of(go),
                ["shapeType"] = shapeType,
                ["faceCount"] = api.FaceCount(mesh),
                ["vertexCount"] = api.VertexCount(mesh),
            }, $"Created ProBuilder {shapeType}: {go.name}");
        });

        /// <summary>`points` (a footprint, 3 or more), `extrudeHeight` (1), `flipNormals`, `name` -> a new extruded polygon mesh.</summary>
        public static UcliToolResult CreatePolyShape(JObject request) => ProBuilderRun.WithApi(request, (api, p) =>
        {
            var pointsToken = ParamReader.Structured(p.Get("points"));
            if (pointsToken == null) return UcliToolResult.Fail("points parameter is required.");
            if (!(pointsToken is JArray pointArray)) return UcliToolResult.Fail("points must be a list of [x,y,z] points.");
            var points = new List<Vector3>();
            foreach (var point in pointArray)
            {
                if (!ParamReader.TryVector3(point, out var vector, out var error) || !vector.HasValue) return UcliToolResult.Fail($"points: {error ?? "a point is missing"}");
                points.Add(vector.Value);
            }
            if (points.Count < 3) return UcliToolResult.Fail("At least 3 points are required for a poly shape.");
            var extrudeHeight = p.Float(1f, "extrudeHeight");
            var flipNormals = p.Bool(false, "flipNormals");
            var name = p.Text("name");

            var go = new GameObject("PolyShape");
            Undo.RegisterCreatedObjectUndo(go, "Create ProBuilder PolyShape");
            var mesh = go.AddComponent(api.MeshType);
            try
            {
                api.CreateFromPolygon(mesh, points, extrudeHeight, flipNormals);
            }
            catch
            {
                Object.DestroyImmediate(go);
                throw;
            }
            if (!string.IsNullOrEmpty(name)) go.name = name;
            GiveDefaultMaterial(api, go);
            api.Rebuild(mesh);

            return UcliToolResult.Ok(new JObject
            {
                ["gameObjectName"] = go.name,
                ["instanceId"] = ObjectIds.Of(go),
                ["pointCount"] = points.Count,
                ["extrudeHeight"] = extrudeHeight,
                ["faceCount"] = api.FaceCount(mesh),
                ["vertexCount"] = api.VertexCount(mesh),
            }, $"Created poly shape: {go.name}");
        });

        /// <summary>`target` (a GameObject with a MeshFilter mesh) -> a ProBuilderMesh built from that mesh and its materials.</summary>
        public static UcliToolResult ConvertToProBuilder(JObject request) => ProBuilderRun.WithApi(request, (api, p) =>
        {
            var go = TargetResolver.FindTarget(p.Target, p.SearchMethod);
            if (go == null) return UcliToolResult.Fail(ProBuilderRun.TargetNotFound);
            if (api.MeshOf(go) != null) return UcliToolResult.Fail($"GameObject '{go.name}' already has a ProBuilderMesh component.");
            var filter = go.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return UcliToolResult.Fail($"GameObject '{go.name}' does not have a MeshFilter with a valid mesh.");

            var mesh = ProBuilderize(api, go);
            return UcliToolResult.Ok(new JObject
            {
                ["gameObjectName"] = go.name,
                ["faceCount"] = api.FaceCount(mesh),
                ["vertexCount"] = api.VertexCount(mesh),
            }, $"Converted '{go.name}' to ProBuilder");
        });

        /// <summary>`targets` (2 or more ProBuilder meshes) -> their geometry merged into the first; the others are left as they are.</summary>
        public static UcliToolResult CombineMeshes(JObject request) => ProBuilderRun.WithApi(request, (api, p) =>
        {
            var targets = p.Strings("targets");
            if (targets == null) return UcliToolResult.Fail("targets parameter is required (list of GameObject names/paths/ids).");
            var meshes = new List<Component>();
            foreach (var target in targets)
            {
                var go = TargetResolver.FindTarget(target, null);
                if (go == null) return UcliToolResult.Fail($"GameObject not found: {target}");
                var mesh = api.MeshOf(go);
                if (mesh == null) return UcliToolResult.Fail($"GameObject '{go.name}' does not have a ProBuilderMesh component.");
                meshes.Add(mesh);
            }
            if (meshes.Count < 2) return UcliToolResult.Fail("At least 2 ProBuilder meshes are required for combining.");

            var first = meshes[0];
            Undo.RegisterCompleteObjectUndo(first, "Combine Meshes");
            api.Combine(meshes, first);
            api.Rebuild(first);
            return UcliToolResult.Ok(new JObject
            {
                ["meshesCombined"] = meshes.Count,
                ["targetName"] = first.gameObject.name,
                ["faceCount"] = api.FaceCount(first),
            }, $"Combined {meshes.Count} meshes");
        });

        /// <summary>`targets` (2 or more; plain meshes are converted first), `name` -> like combine-meshes, the result renamed.</summary>
        public static UcliToolResult MergeObjects(JObject request) => ProBuilderRun.WithApi(request, (api, p) =>
        {
            var targets = p.Strings("targets");
            if (targets == null) return UcliToolResult.Fail("targets parameter is required (list of GameObject names/paths/ids).");
            if (targets.Length < 2) return UcliToolResult.Fail("At least 2 targets are required for merging.");
            var meshes = new List<Component>();
            var plain = new List<GameObject>();
            foreach (var target in targets)
            {
                var go = TargetResolver.FindTarget(target, null);
                if (go == null) return UcliToolResult.Fail($"GameObject not found: {target}");
                var mesh = api.MeshOf(go);
                if (mesh != null) meshes.Add(mesh);
                else plain.Add(go);
            }
            Undo.IncrementCurrentGroup();
            foreach (var go in plain)
            {
                var filter = go.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) return UcliToolResult.Fail($"Failed to convert '{go.name}' to ProBuilder mesh.");
                meshes.Add(ProBuilderize(api, go));
            }
            if (meshes.Count < 2) return UcliToolResult.Fail("Need at least 2 meshes after conversion.");

            var first = meshes[0];
            Undo.RegisterCompleteObjectUndo(first, "Merge Objects");
            api.Combine(meshes, first);
            api.Rebuild(first);
            var resultName = p.Text("name");
            if (!string.IsNullOrEmpty(resultName))
            {
                Undo.RecordObject(first.gameObject, "Merge Objects");
                first.gameObject.name = resultName;
            }
            return UcliToolResult.Ok(new JObject
            {
                ["mergedCount"] = targets.Length,
                ["convertedCount"] = plain.Count,
                ["targetName"] = first.gameObject.name,
                ["faceCount"] = api.FaceCount(first),
                ["vertexCount"] = api.VertexCount(first),
            }, $"Merged {targets.Length} objects into '{first.gameObject.name}'");
        });

        /// <summary>Adds a ProBuilderMesh to <paramref name="go"/> built from its MeshFilter mesh, as ProBuilder's "ProBuilderize" does.</summary>
        private static Component ProBuilderize(ProBuilderApi api, GameObject go)
        {
            var source = go.GetComponent<MeshFilter>().sharedMesh;
            var renderer = go.GetComponent<MeshRenderer>();
            var materials = renderer != null ? renderer.sharedMaterials : new Material[0];
            var mesh = api.AddMesh(go);
            api.Import(mesh, source, materials);
            api.Rebuild(mesh);
            return mesh;
        }

        /// <summary>A new mesh without a material gets ProBuilder's default one (what its own shape tool does), so it does not render as missing.</summary>
        private static void GiveDefaultMaterial(ProBuilderApi api, GameObject go)
        {
            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null && renderer.sharedMaterials.All(material => material == null)) renderer.sharedMaterial = api.DefaultMaterial;
        }
    }
}
