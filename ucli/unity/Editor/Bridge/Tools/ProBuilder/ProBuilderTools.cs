using System.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The `pb.*` wire types (ProBuilder, reached only by reflection through <see cref="ProBuilderApi"/>). Values may come
    /// inside `properties` or at the top level, so each entry lists both.
    /// </summary>
    internal static class ProBuilderTools
    {
        private static readonly string[] Mesh = { "target", "searchMethod", "properties" };

        private static readonly string[] ShapeKeys =
        {
            "properties", "shapeType", "name", "position", "rotation", "size", "width", "height", "depth", "radius",
            "axisDivisions", "segments", "heightCuts", "smoothing", "subdivAxis", "subdivisions", "rows", "columns",
            "outerRadius", "ringRadius", "innerRadius", "tubeRadius", "smooth", "horizontalCircumference",
            "verticalCircumference", "thickness", "subdivHeight", "widthCuts", "axis", "steps", "buildSides", "circumference",
            "angle", "radialCuts", "insideFaces", "outsideFaces", "frontFaces", "backFaces", "endCaps", "ledgeHeight", "legWidth",
        };

        public static void Register(BridgeToolTable table)
        {
            // Creation and whole meshes.
            table.Register("pb.create-shape", ProBuilderShapeOps.CreateShape, ShapeKeys);
            table.Register("pb.create-poly-shape", ProBuilderShapeOps.CreatePolyShape, "properties", "points", "extrudeHeight", "flipNormals", "name");
            table.Register("pb.convert-to-probuilder", ProBuilderShapeOps.ConvertToProBuilder, "target", "searchMethod");
            table.Register("pb.combine-meshes", ProBuilderShapeOps.CombineMeshes, "targets", "properties");
            table.Register("pb.merge-objects", ProBuilderShapeOps.MergeObjects, "targets", "name", "properties");

            // Faces.
            table.Register("pb.create-polygon", ProBuilderFaceOps.CreatePolygon, With("vertexIndices", "unordered"));
            table.Register("pb.duplicate-and-flip", ProBuilderFaceOps.DuplicateAndFlip, With("faceIndices"));
            table.Register("pb.extrude-faces", ProBuilderFaceOps.ExtrudeFaces, With("faceIndices", "distance", "method"));
            table.Register("pb.connect-elements", ProBuilderFaceOps.ConnectElements, With("faceIndices", "edgeIndices", "edges"));
            table.Register("pb.delete-faces", ProBuilderFaceOps.DeleteFaces, With("faceIndices"));
            table.Register("pb.detach-faces", ProBuilderFaceOps.DetachFaces, With("faceIndices", "deleteSourceFaces", "deleteSource"));
            table.Register("pb.flip-normals", ProBuilderFaceOps.FlipNormals, With("faceIndices"));
            table.Register("pb.merge-faces", ProBuilderFaceOps.MergeFaces, With("faceIndices"));
            table.Register("pb.subdivide", ProBuilderFaceOps.Subdivide, With("faceIndices"));
            table.Register("pb.select-faces", ProBuilderFaceOps.SelectFaces,
                With("direction", "tolerance", "growFrom", "growAngle", "floodFrom", "floodAngle", "loopFrom", "ring"));

            // Edges.
            table.Register("pb.extrude-edges", ProBuilderEdgeOps.ExtrudeEdges, With("edgeIndices", "edges", "distance", "asGroup"));
            table.Register("pb.bevel-edges", ProBuilderEdgeOps.BevelEdges, With("edgeIndices", "edges", "amount"));
            table.Register("pb.bridge-edges", ProBuilderEdgeOps.BridgeEdges, With("edgeA", "edgeB", "allowNonManifold", "allowNonManifoldGeometry"));
            table.Register("pb.append-vertices-to-edge", ProBuilderEdgeOps.AppendVerticesToEdge, With("edgeIndices", "edges", "count"));

            // Vertices.
            table.Register("pb.merge-vertices", ProBuilderVertexOps.MergeVertices, With("vertexIndices", "collapseToFirst"));
            table.Register("pb.weld-vertices", ProBuilderVertexOps.WeldVertices, With("vertexIndices", "radius", "neighborRadius"));
            table.Register("pb.split-vertices", ProBuilderVertexOps.SplitVertices, With("vertexIndices"));
            table.Register("pb.move-vertices", ProBuilderVertexOps.MoveVertices, With("vertexIndices", "offset"));
            table.Register("pb.insert-vertex", ProBuilderVertexOps.InsertVertex, With("point", "position", "edge", "faceIndex"));

            // Surface: materials, colors, UVs, smoothing.
            table.Register("pb.set-face-material", ProBuilderSurfaceOps.SetFaceMaterial, With("faceIndices", "materialPath"));
            table.Register("pb.set-face-color", ProBuilderSurfaceOps.SetFaceColor, With("faceIndices", "color", "skipMaterialSwap"));
            table.Register("pb.set-face-uvs", ProBuilderSurfaceOps.SetFaceUvs, With("faceIndices", "scale", "offset", "rotation", "flipU", "flipV"));
            table.Register("pb.set-smoothing", ProBuilderSurfaceOps.SetSmoothing, With("faceIndices", "smoothingGroup"));
            table.Register("pb.auto-smooth", ProBuilderSurfaceOps.AutoSmooth, With("angleThreshold", "faceIndices"));

            // The mesh as a whole: info, checks, pivot.
            table.Register("pb.get-mesh-info", ProBuilderMeshOps.Info, With("include"));
            table.Register("pb.validate-mesh", ProBuilderMeshOps.Validate, Mesh);
            table.Register("pb.repair-mesh", ProBuilderMeshOps.Repair, Mesh);
            table.Register("pb.set-pivot", ProBuilderMeshOps.SetPivot, With("position", "worldPosition"));
            table.Register("pb.center-pivot", ProBuilderMeshOps.CenterPivot, Mesh);
            table.Register("pb.freeze-transform", ProBuilderMeshOps.FreezeTransform, Mesh);
        }

        private static string[] With(params string[] keys) => Mesh.Concat(keys).ToArray();
    }
}
