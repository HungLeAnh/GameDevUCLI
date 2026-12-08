using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ucli.Tests
{
    /// <summary>
    /// The pb commands against a real ProBuilder: reply shapes (MCP for Unity's keys, the dailycooking goldens where they
    /// exist) and the change each one makes to the mesh. Runs where com.unity.probuilder is installed (DailyCooking);
    /// elsewhere every test is inconclusive (ProBuilderApiTests covers the "not installed" answer).
    /// </summary>
    public class ProBuilderOpsTests : TempAssetTestBase
    {
        private const string Prefix = "UcliPb";

        private ProBuilderApi _api;

        [SetUp]
        public void RequireProBuilder()
        {
            _api = ProBuilderApi.Current;
            Assume.That(_api, Is.Not.Null, "com.unity.probuilder is not installed in this project");
        }

        [TearDown]
        public void DestroyMeshes()
        {
            foreach (var go in SceneManager.GetActiveScene().GetRootGameObjects().Where(g => g.name.StartsWith(Prefix)))
            {
                Object.DestroyImmediate(go);
            }
        }

        private static JObject P(string json) => JObject.Parse(json);

        private static JObject Ok(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (JObject)result.Data;
        }

        private static string[] Keys(JObject data) => data.Properties().Select(p => p.Name).ToArray();

        private Component Cube(string name = Prefix + "Cube", string extra = "")
        {
            Ok(ProBuilderShapeOps.CreateShape(P($"{{\"properties\":{{\"shapeType\":\"Cube\",\"name\":\"{name}\"{extra}}}}}")));
            return _api.MeshOf(GameObject.Find(name));
        }

        private static JObject On(Component mesh, string properties = "{}") =>
            new JObject { ["target"] = mesh.gameObject.name, ["properties"] = JObject.Parse(properties) };

        // ---- creation ----

        [Test]
        public void CreateShapeAnswersLikeTheCylinderGolden()
        {
            var data = Ok(ProBuilderShapeOps.CreateShape(P("{\"properties\":{\"shapeType\":\"Cylinder\",\"name\":\"UcliPbCylinder\"}}")));

            CollectionAssert.AreEqual(new[] { "gameObjectName", "instanceId", "shapeType", "faceCount", "vertexCount" }, Keys(data));
            Assert.AreEqual("UcliPbCylinder", (string)data["gameObjectName"]);
            Assert.AreEqual(ObjectIds.Of(GameObject.Find("UcliPbCylinder")), (int)data["instanceId"]);
            Assert.AreEqual("Cylinder", (string)data["shapeType"]);
            Assert.AreEqual(72, (int)data["faceCount"]);
            Assert.AreEqual(240, (int)data["vertexCount"]);
        }

        [Test]
        public void CreateShapePlacesTheMeshAndGivesItProBuildersDefaultMaterial()
        {
            var mesh = Cube(extra: ",\"position\":[1,2,3],\"rotation\":[0,90,0]");

            Assert.AreEqual(new Vector3(1, 2, 3), mesh.transform.position);
            Assert.AreEqual(90f, mesh.transform.eulerAngles.y, 0.01f);
            Assert.AreEqual(_api.DefaultMaterial, mesh.GetComponent<MeshRenderer>().sharedMaterial);
        }

        [Test]
        public void CreateShapeIsOneUndoStep()
        {
            Cube();
            Undo.PerformUndo();

            Assert.IsNull(GameObject.Find(Prefix + "Cube"));
        }

        [Test]
        public void CreateShapeOfAnUnknownTypeListsTheValidOnes()
        {
            var result = ProBuilderShapeOps.CreateShape(P("{\"properties\":{\"shapeType\":\"Blob\"}}"));

            StringAssert.StartsWith("Unknown shape type 'Blob'. Valid types: Cube, ", result.Error);
        }

        [Test]
        public void CreateShapeNeedsAShapeType()
        {
            Assert.AreEqual("shapeType parameter is required.", ProBuilderShapeOps.CreateShape(P("{}")).Error);
        }

        [Test]
        public void CreatePolyShapeAnswersLikeItsGolden()
        {
            var data = Ok(ProBuilderShapeOps.CreatePolyShape(P(
                "{\"properties\":{\"points\":[[0,0,0],[1,0,0],[1,0,1],[0,0,1]],\"extrudeHeight\":1,\"name\":\"UcliPbPoly\"}}")));

            CollectionAssert.AreEqual(new[] { "gameObjectName", "instanceId", "pointCount", "extrudeHeight", "faceCount", "vertexCount" }, Keys(data));
            Assert.AreEqual("UcliPbPoly", (string)data["gameObjectName"]);
            Assert.AreEqual(4, (int)data["pointCount"]);
            Assert.AreEqual(JTokenType.Float, data["extrudeHeight"].Type);
            Assert.AreEqual(1.0, (double)data["extrudeHeight"]);
            Assert.AreEqual(6, (int)data["faceCount"]);
            Assert.AreEqual(24, (int)data["vertexCount"]);
        }

        [Test]
        public void CreatePolyShapeNeedsThreePoints()
        {
            Assert.AreEqual("points parameter is required.", ProBuilderShapeOps.CreatePolyShape(P("{}")).Error);
            Assert.AreEqual("At least 3 points are required for a poly shape.",
                ProBuilderShapeOps.CreatePolyShape(P("{\"properties\":{\"points\":[[0,0,0],[1,0,0]]}}")).Error);
        }

        [Test]
        public void CreatePolygonWithoutATargetAnswersLikeItsGolden()
        {
            var result = ProBuilderFaceOps.CreatePolygon(P("{\"properties\":{\"points\":[[0,0,0],[1,0,0],[0,0,1]],\"name\":\"UcliPbPolygon\"}}"));

            Assert.AreEqual("Target GameObject not found.", result.Error);
        }

        [Test]
        public void CreatePolygonJoinsExistingVerticesIntoAFace()
        {
            var mesh = Cube();

            var data = Ok(ProBuilderFaceOps.CreatePolygon(On(mesh, "{\"vertexIndices\":[0,1,2]}")));

            CollectionAssert.AreEqual(new[] { "vertexCount", "unordered", "faceCreated", "faceCount" }, Keys(data));
            Assert.IsTrue((bool)data["faceCreated"]);
            Assert.AreEqual(7, _api.FaceCount(mesh));
        }

        [Test]
        public void ConvertToProBuilderImportsAPrimitive()
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = Prefix + "Primitive";

            var data = Ok(ProBuilderShapeOps.ConvertToProBuilder(P($"{{\"target\":\"{cube.name}\"}}")));

            CollectionAssert.AreEqual(new[] { "gameObjectName", "faceCount", "vertexCount" }, Keys(data));
            Assert.IsNotNull(_api.MeshOf(cube));
            Assert.Greater((int)data["faceCount"], 0);
            Assert.AreEqual($"GameObject '{cube.name}' already has a ProBuilderMesh component.",
                ProBuilderShapeOps.ConvertToProBuilder(P($"{{\"target\":\"{cube.name}\"}}")).Error);
        }

        [Test]
        public void CombineMeshesMergesTheGeometryIntoTheFirst()
        {
            var first = Cube(Prefix + "A");
            Cube(Prefix + "B", ",\"position\":[3,0,0]");

            var data = Ok(ProBuilderShapeOps.CombineMeshes(P("{\"targets\":[\"UcliPbA\",\"UcliPbB\"]}")));

            CollectionAssert.AreEqual(new[] { "meshesCombined", "targetName", "faceCount" }, Keys(data));
            Assert.AreEqual(2, (int)data["meshesCombined"]);
            Assert.AreEqual(Prefix + "A", (string)data["targetName"]);
            Assert.AreEqual(12, _api.FaceCount(first));
        }

        [Test]
        public void CombineMeshesNeedsProBuilderMeshes()
        {
            Assert.AreEqual("GameObject not found: UcliPbNope", ProBuilderShapeOps.CombineMeshes(P("{\"targets\":[\"UcliPbNope\"]}")).Error);
            Cube(Prefix + "A");
            Assert.AreEqual("At least 2 ProBuilder meshes are required for combining.",
                ProBuilderShapeOps.CombineMeshes(P("{\"targets\":[\"UcliPbA\"]}")).Error);
        }

        [Test]
        public void MergeObjectsConvertsPlainMeshesAndRenamesTheResult()
        {
            var first = Cube(Prefix + "A");
            var plain = GameObject.CreatePrimitive(PrimitiveType.Cube);
            plain.name = Prefix + "Plain";

            var data = Ok(ProBuilderShapeOps.MergeObjects(P("{\"targets\":\"UcliPbA,UcliPbPlain\",\"properties\":{\"name\":\"UcliPbMerged\"}}")));

            CollectionAssert.AreEqual(new[] { "mergedCount", "convertedCount", "targetName", "faceCount", "vertexCount" }, Keys(data));
            Assert.AreEqual(1, (int)data["convertedCount"]);
            Assert.AreEqual("UcliPbMerged", first.gameObject.name);
            Assert.Greater(_api.FaceCount(first), 6);
        }

        // ---- faces ----

        [Test]
        public void ExtrudeFacesAddsTheSideFaces()
        {
            var mesh = Cube();

            var data = Ok(ProBuilderFaceOps.ExtrudeFaces(On(mesh, "{\"faceIndices\":[0],\"distance\":0.5}")));

            CollectionAssert.AreEqual(new[] { "facesExtruded", "distance", "method", "faceCount" }, Keys(data));
            Assert.AreEqual("FaceNormal", (string)data["method"]);
            Assert.AreEqual(0.5, (double)data["distance"]);
            Assert.AreEqual(10, _api.FaceCount(mesh));
        }

        [Test]
        public void ExtrudeFacesRejectsAnUnknownMethodAndABadIndex()
        {
            var mesh = Cube();

            Assert.AreEqual("Unknown extrude method 'Sideways'. Valid: FaceNormal, VertexNormal, IndividualFaces",
                ProBuilderFaceOps.ExtrudeFaces(On(mesh, "{\"faceIndices\":[0],\"method\":\"Sideways\"}")).Error);
            Assert.AreEqual("Face index 9 out of range (0-5).", ProBuilderFaceOps.ExtrudeFaces(On(mesh, "{\"faceIndices\":[9]}")).Error);
        }

        [Test]
        public void DeleteFacesRemovesThemAndUndoBringsThemBack()
        {
            var mesh = Cube();

            var data = Ok(ProBuilderFaceOps.DeleteFaces(On(mesh, "{\"faceIndices\":[0]}")));
            Assert.AreEqual(new JObject { ["facesDeleted"] = 1, ["faceCount"] = 5 }, data);

            Undo.PerformUndo();
            Assert.AreEqual(6, _api.FaceCount(mesh));
        }

        [Test]
        public void DeleteFacesNeedsTheirIndices()
        {
            Assert.AreEqual("faceIndices parameter is required.", ProBuilderFaceOps.DeleteFaces(On(Cube())).Error);
        }

        [Test]
        public void DetachFacesCopiesTheFaceUnlessTheSourceIsDeleted()
        {
            var mesh = Cube();

            var data = Ok(ProBuilderFaceOps.DetachFaces(On(mesh, "{\"faceIndices\":[0]}")));

            CollectionAssert.AreEqual(new[] { "facesDetached", "deleteSourceFaces", "faceCount" }, Keys(data));
            Assert.AreEqual(7, _api.FaceCount(mesh));
        }

        [Test]
        public void FlipNormalsTurnsTheFaceAround()
        {
            var mesh = Cube();
            var before = Normal(mesh, 0);

            Assert.AreEqual(new JObject { ["facesFlipped"] = 1 }, Ok(ProBuilderFaceOps.FlipNormals(On(mesh, "{\"faceIndices\":[0]}"))));

            Assert.AreEqual(-before, Normal(mesh, 0));
        }

        [Test]
        public void MergeFacesJoinsThemIntoOne()
        {
            var mesh = Cube();

            Ok(ProBuilderFaceOps.MergeFaces(On(mesh, "{\"faceIndices\":[0,1]}")));

            Assert.AreEqual(5, _api.FaceCount(mesh));
        }

        [Test]
        public void SubdivideAndConnectElementsSplitAFace()
        {
            var mesh = Cube();

            CollectionAssert.AreEqual(new[] { "faceCount", "vertexCount" }, Keys(Ok(ProBuilderFaceOps.Subdivide(On(mesh, "{\"faceIndices\":[0]}")))));
            var afterSubdivide = _api.FaceCount(mesh);
            Assert.Greater(afterSubdivide, 6);

            CollectionAssert.AreEqual(new[] { "faceCount" }, Keys(Ok(ProBuilderFaceOps.ConnectElements(On(mesh, "{\"faceIndices\":[0]}")))));
            Assert.Greater(_api.FaceCount(mesh), afterSubdivide);
        }

        [Test]
        public void ConnectElementsNeedsFacesOrEdges()
        {
            Assert.AreEqual("Either faceIndices or edgeIndices/edges parameter is required.", ProBuilderFaceOps.ConnectElements(On(Cube())).Error);
        }

        [Test]
        public void DuplicateAndFlipAddsABackFace()
        {
            var mesh = Cube();

            Ok(ProBuilderFaceOps.DuplicateAndFlip(On(mesh, "{\"faceIndices\":[0]}")));

            Assert.AreEqual(7, _api.FaceCount(mesh));
        }

        [Test]
        public void SelectFacesByDirectionFindsTheTopOfACube()
        {
            var mesh = Cube();

            var data = Ok(ProBuilderFaceOps.SelectFaces(On(mesh, "{\"direction\":\"up\"}")));

            CollectionAssert.AreEqual(new[] { "faceIndices", "count", "totalFaces" }, Keys(data));
            Assert.AreEqual(1, (int)data["count"]);
            Assert.AreEqual(6, (int)data["totalFaces"]);
            Assert.AreEqual(Vector3.up, Normal(mesh, (int)data["faceIndices"][0]));
        }

        // ---- edges ----

        [Test]
        public void ExtrudeEdgesAddsAFace()
        {
            var mesh = Cube();

            var data = Ok(ProBuilderEdgeOps.ExtrudeEdges(On(mesh, "{\"edgeIndices\":[0],\"distance\":0.5}")));

            CollectionAssert.AreEqual(new[] { "edgesExtruded", "distance", "faceCount" }, Keys(data));
            Assert.AreEqual(7, _api.FaceCount(mesh));
        }

        [Test]
        public void BevelEdgesAddsFaces()
        {
            var mesh = Cube();

            var data = Ok(ProBuilderEdgeOps.BevelEdges(On(mesh, "{\"edgeIndices\":[0],\"amount\":0.1}")));

            CollectionAssert.AreEqual(new[] { "edgesBeveled", "amount", "faceCount" }, Keys(data));
            Assert.Greater(_api.FaceCount(mesh), 6);
        }

        [Test]
        public void EdgeCommandsNeedEdgesThatExist()
        {
            var mesh = Cube();

            Assert.AreEqual("edgeIndices or edges parameter is required.", ProBuilderEdgeOps.BevelEdges(On(mesh)).Error);
            Assert.AreEqual("Edge index 99 out of range (0-11).", ProBuilderEdgeOps.ExtrudeEdges(On(mesh, "{\"edgeIndices\":[99]}")).Error);
            Assert.AreEqual("edgeA and edgeB parameters are required (as {a, b} vertex index pairs).", ProBuilderEdgeOps.BridgeEdges(On(mesh)).Error);
        }

        [Test]
        public void AppendVerticesToEdgeAddsVertices()
        {
            var mesh = Cube();
            var before = _api.VertexCount(mesh);

            var data = Ok(ProBuilderEdgeOps.AppendVerticesToEdge(On(mesh, "{\"edgeIndices\":[0],\"count\":1}")));

            CollectionAssert.AreEqual(new[] { "edgesModified", "pointsPerEdge", "vertexCount", "faceCount" }, Keys(data));
            Assert.Greater(_api.VertexCount(mesh), before);
        }

        // ---- vertices ----

        [Test]
        public void MoveVerticesOffsetsThem()
        {
            var mesh = Cube();
            var before = _api.Positions(mesh)[0];

            var data = Ok(ProBuilderVertexOps.MoveVertices(On(mesh, "{\"vertexIndices\":[0],\"offset\":[0,1,0]}")));

            Assert.AreEqual(new JObject { ["verticesMoved"] = 1, ["offset"] = new JArray(0f, 1f, 0f) }, data);
            Assert.AreEqual(before + Vector3.up, _api.Positions(mesh)[0]);
        }

        [Test]
        public void VertexCommandsNeedTheirIndices()
        {
            var mesh = Cube();

            Assert.AreEqual("vertexIndices parameter is required.", ProBuilderVertexOps.MergeVertices(On(mesh)).Error);
            Assert.AreEqual("offset parameter is required ([x,y,z]).", ProBuilderVertexOps.MoveVertices(On(mesh, "{\"vertexIndices\":[0]}")).Error);
            Assert.AreEqual("Vertex index 99 out of range (0-23).", ProBuilderVertexOps.MoveVertices(On(mesh, "{\"vertexIndices\":[99],\"offset\":[0,1,0]}")).Error);
        }

        [Test]
        public void MergeWeldAndSplitVerticesAnswerTheirCounts()
        {
            var mesh = Cube();

            CollectionAssert.AreEqual(new[] { "verticesMerged", "collapseToFirst", "resultIndex", "vertexCount" },
                Keys(Ok(ProBuilderVertexOps.MergeVertices(On(mesh, "{\"vertexIndices\":[0,1]}")))));
            CollectionAssert.AreEqual(new[] { "inputCount", "resultCount", "radius", "vertexCount" },
                Keys(Ok(ProBuilderVertexOps.WeldVertices(On(mesh, "{\"vertexIndices\":[0,1,2],\"radius\":0.01}")))));
            CollectionAssert.AreEqual(new[] { "verticesSplit", "vertexCount" },
                Keys(Ok(ProBuilderVertexOps.SplitVertices(On(mesh, "{\"vertexIndices\":[0]}")))));
        }

        [Test]
        public void InsertVertexOnAnEdgeAddsAVertex()
        {
            var mesh = Cube();
            var (a, b) = _api.FaceEdges(_api.Faces(mesh)[0])[0];
            var positions = _api.Positions(mesh);
            var middle = (positions[a] + positions[b]) / 2f;
            var before = _api.VertexCount(mesh);

            var data = Ok(ProBuilderVertexOps.InsertVertex(On(mesh,
                $"{{\"edge\":[{a},{b}],\"point\":[{middle.x},{middle.y},{middle.z}]}}")));

            CollectionAssert.AreEqual(new[] { "point", "vertexCount", "faceCount" }, Keys(data));
            Assert.Greater(_api.VertexCount(mesh), before);
        }

        // ---- surface ----

        [Test]
        public void SetFaceMaterialPutsTheMaterialOnTheRenderer()
        {
            var mesh = Cube();
            var path = TempFolder + "/UcliPbMat.mat";
            AssetDatabase.CreateAsset(new Material(Shader.Find("Hidden/InternalErrorShader")), path);

            var data = Ok(ProBuilderSurfaceOps.SetFaceMaterial(new JObject
            {
                ["target"] = mesh.gameObject.name, ["materialPath"] = path, ["properties"] = P("{\"faceIndices\":[0]}"),
            }));

            Assert.AreEqual(new JObject { ["facesModified"] = 1, ["materialPath"] = path }, data);
            CollectionAssert.Contains(mesh.GetComponent<MeshRenderer>().sharedMaterials, AssetDatabase.LoadAssetAtPath<Material>(path));
        }

        [Test]
        public void SetFaceMaterialNeedsAMaterialThatExists()
        {
            var mesh = Cube();

            Assert.AreEqual("materialPath parameter is required.", ProBuilderSurfaceOps.SetFaceMaterial(On(mesh)).Error);
            Assert.AreEqual("Material not found at path: Assets/None.mat",
                ProBuilderSurfaceOps.SetFaceMaterial(On(mesh, "{\"materialPath\":\"Assets/None.mat\"}")).Error);
        }

        [Test]
        public void SetFaceColorAnswersTheColor()
        {
            var data = Ok(ProBuilderSurfaceOps.SetFaceColor(On(Cube(), "{\"faceIndices\":[0],\"color\":[1,0,0,1],\"skipMaterialSwap\":true}")));

            Assert.AreEqual(new JObject { ["facesModified"] = 1, ["color"] = new JArray(1f, 0f, 0f, 1f) }, data);
        }

        [Test]
        public void SetFaceUvsChangesTheFacesAutoUvSettings()
        {
            var mesh = Cube();

            Ok(ProBuilderSurfaceOps.SetFaceUvs(On(mesh, "{\"faceIndices\":[0],\"scale\":[2,2],\"rotation\":45}")));

            var uv = Member(_api.Faces(mesh)[0], "uv");
            Assert.AreEqual(new Vector2(2, 2), Member(uv, "scale"));
            Assert.AreEqual(45f, Member(uv, "rotation"));
        }

        [Test]
        public void SetSmoothingPutsFacesInAGroup()
        {
            var mesh = Cube();

            var data = Ok(ProBuilderSurfaceOps.SetSmoothing(On(mesh, "{\"faceIndices\":[0,1],\"smoothingGroup\":1}")));

            Assert.AreEqual(new JObject { ["facesModified"] = 2, ["smoothingGroup"] = 1 }, data);
            Assert.AreEqual(1, _api.SmoothingGroup(_api.Faces(mesh)[1]));
        }

        [Test]
        public void AutoSmoothAnswersItsThreshold()
        {
            var data = Ok(ProBuilderSurfaceOps.AutoSmooth(On(Cube(), "{\"angleThreshold\":30}")));

            Assert.AreEqual(new JObject { ["angleThreshold"] = 30f, ["faceCount"] = 6 }, data);
        }

        // ---- mesh: info, checks, pivot ----

        [Test]
        public void GetMeshInfoSummarisesACube()
        {
            var mesh = Cube();

            var data = Ok(ProBuilderMeshOps.Info(On(mesh)));

            CollectionAssert.AreEqual(new[] { "gameObjectName", "instanceId", "faceCount", "vertexCount", "bounds", "materials" }, Keys(data));
            Assert.AreEqual(6, (int)data["faceCount"]);
            Assert.AreEqual(24, (int)data["vertexCount"]);
            CollectionAssert.AreEqual(new[] { "center", "size" }, Keys((JObject)data["bounds"]));
        }

        [Test]
        public void GetMeshInfoListsFacesAndEdgesOnRequest()
        {
            var data = Ok(ProBuilderMeshOps.Info(On(Cube(), "{\"include\":\"all\"}")));

            Assert.AreEqual(6, ((JArray)data["faces"]).Count);
            CollectionAssert.AreEqual(new[] { "index", "smoothingGroup", "manualUV", "normal", "center", "direction" }, Keys((JObject)data["faces"][0]));
            Assert.IsFalse((bool)data["truncated"]);
            Assert.AreEqual(12, (int)data["edgeCount"]);
            CollectionAssert.AreEqual(new[] { "index", "vertexA", "vertexB", "positionA", "positionB" }, Keys((JObject)data["edges"][0]));
            Assert.IsFalse((bool)data["edgesTruncated"]);
        }

        [Test]
        public void ValidateAndRepairACleanCube()
        {
            var mesh = Cube();

            Assert.AreEqual(JObject.Parse("{\"healthy\":true,\"faceCount\":6,\"vertexCount\":24,\"degenerateTriangles\":0,\"unusedVertices\":0,\"issues\":[]}"),
                Ok(ProBuilderMeshOps.Validate(On(mesh))));
            Assert.AreEqual(JObject.Parse("{\"degenerateTrianglesRemoved\":0,\"faceCount\":6,\"vertexCount\":24}"), Ok(ProBuilderMeshOps.Repair(On(mesh))));
        }

        [Test]
        public void SetPivotMovesTheTransformButNotTheGeometry()
        {
            var mesh = Cube();
            var worldBefore = mesh.transform.TransformPoint(_api.Positions(mesh)[0]);

            Assert.AreEqual(JObject.Parse("{\"position\":[1.0,0.0,0.0]}"), Ok(ProBuilderMeshOps.SetPivot(On(mesh, "{\"position\":[1,0,0]}"))));

            Assert.AreEqual(new Vector3(1, 0, 0), mesh.transform.position);
            Assert.AreEqual(worldBefore, mesh.transform.TransformPoint(_api.Positions(mesh)[0]));
        }

        [Test]
        public void CenterPivotPutsThePivotBackInTheMiddle()
        {
            var mesh = Cube();
            Ok(ProBuilderMeshOps.SetPivot(On(mesh, "{\"position\":[1,0,0]}")));

            var data = Ok(ProBuilderMeshOps.CenterPivot(On(mesh)));

            CollectionAssert.AreEqual(new[] { "offset", "newPosition" }, Keys(data));
            Assert.AreEqual(Vector3.zero, mesh.transform.position);
            Assert.AreEqual("Pivot is already centered", ProBuilderMeshOps.CenterPivot(On(mesh)).Message);
        }

        [Test]
        public void FreezeTransformBakesThePlacementIntoTheVertices()
        {
            var mesh = Cube(extra: ",\"position\":[1,2,3]");

            Assert.AreEqual(new JObject { ["vertexCount"] = 24 }, Ok(ProBuilderMeshOps.FreezeTransform(On(mesh))));

            Assert.AreEqual(Vector3.zero, mesh.transform.position);
            Assert.AreEqual(new Vector3(1, 2, 3), ProBuilderGeometry.BoundsCenter(_api.Positions(mesh)));
        }

        private Vector3 Normal(Component mesh, int face)
        {
            var normal = ProBuilderGeometry.FaceNormal(_api.Positions(mesh), _api.FaceIndexes(_api.Faces(mesh)[face]));
            return new Vector3(Mathf.Round(normal.x), Mathf.Round(normal.y), Mathf.Round(normal.z));
        }

        private static object Member(object target, string name) => target.GetType().GetProperty(name).GetValue(target);
    }
}
