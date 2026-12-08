using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The one way into ProBuilder (com.unity.probuilder), which ucli does not depend on. Its types and methods are found
    /// by name once, the first time a pb command runs (a domain reload starts over), and every pb op calls ProBuilder
    /// through this class. <see cref="Current"/> is null when the package is not in the project. A member a ProBuilder
    /// version lacks stays null and only the op that needs it fails, naming it (<see cref="MissingMembers"/>).
    /// </summary>
    internal sealed class ProBuilderApi
    {
        public const string PackageId = "com.unity.probuilder";
        public const string NotInstalled = "pb needs " + PackageId;

        private const string RuntimeAssembly = "Unity.ProBuilder";
        private const string EditorAssembly = "Unity.ProBuilder.Editor";
        private const string Core = "UnityEngine.ProBuilder.";
        private const string MeshOps = "UnityEngine.ProBuilder.MeshOperations.";
        private const BindingFlags StaticPublic = BindingFlags.Static | BindingFlags.Public;
        private const BindingFlags InstancePublic = BindingFlags.Instance | BindingFlags.Public;

        private static Func<string, string, Type> s_find = (name, assembly) => OptionalPackage.Find(name, assembly);
        private static ProBuilderApi s_current;
        private static bool s_loaded;

        private readonly Func<string, string, Type> _find;
        private readonly List<string> _missing = new List<string>();
        private readonly Dictionary<string, MethodInfo> _generators = new Dictionary<string, MethodInfo>();

        private readonly Type _faceType;
        private readonly Type _edgeType;
        private readonly Type _pivotType;
        private readonly Type _shapeTypeEnum;
        private readonly Type _extrudeMethodEnum;
        private readonly Type _axisEnum;
        private readonly Type _shapeGenerator;
        private readonly Type _faceList;
        private readonly Type _edgeList;
        private readonly Type _faceArray;
        private readonly Type _meshList;

        private readonly PropertyInfo _faces;
        private readonly PropertyInfo _positions;
        private readonly PropertyInfo _faceCount;
        private readonly PropertyInfo _vertexCount;
        private readonly PropertyInfo _sharedVertices;
        private readonly PropertyInfo _faceIndexes;
        private readonly PropertyInfo _faceEdges;
        private readonly PropertyInfo _smoothingGroup;
        private readonly PropertyInfo _manualUv;
        private readonly PropertyInfo _submeshIndex;
        private readonly PropertyInfo _faceUv;
        private readonly FieldInfo _edgeA;
        private readonly FieldInfo _edgeB;
        private readonly ConstructorInfo _newEdge;
        private readonly PropertyInfo _defaultMaterial;

        private readonly MethodInfo _toMesh;
        private readonly MethodInfo _refresh;
        private readonly MethodInfo _optimize;
        private readonly MethodInfo _reverseFace;
        private readonly MethodInfo _setMaterial;
        private readonly MethodInfo _setFaceColor;
        private readonly MethodInfo _refreshUv;
        private readonly MethodInfo _createShape;
        private readonly MethodInfo _createFromPolygon;
        private readonly MethodInfo _extrudeFaces;
        private readonly MethodInfo _extrudeEdges;
        private readonly MethodInfo _detachFaces;
        private readonly MethodInfo _bevelEdges;
        private readonly MethodInfo _deleteFaces;
        private readonly MethodInfo _bridge;
        private readonly MethodInfo _createPolygon;
        private readonly MethodInfo _duplicateAndFlip;
        private readonly MethodInfo _insertVertexOnEdge;
        private readonly MethodInfo _insertVertexInFace;
        private readonly MethodInfo _appendVerticesToEdge;
        private readonly MethodInfo _connectFaces;
        private readonly MethodInfo _connectEdges;
        private readonly MethodInfo _mergeFaces;
        private readonly MethodInfo _combine;
        private readonly MethodInfo _mergeVertices;
        private readonly MethodInfo _weldVertices;
        private readonly MethodInfo _splitVertices;
        private readonly MethodInfo _growSelection;
        private readonly MethodInfo _floodSelection;
        private readonly MethodInfo _faceLoop;
        private readonly MethodInfo _applySmoothingGroups;
        private readonly MethodInfo _removeDegenerateTriangles;
        private readonly ConstructorInfo _newImporter;
        private readonly MethodInfo _import;

        /// <summary>The ProBuilder in this project, or null when the package is not installed.</summary>
        public static ProBuilderApi Current
        {
            get
            {
                if (!s_loaded)
                {
                    s_current = Load(s_find);
                    s_loaded = true;
                }
                return s_current;
            }
        }

        /// <summary>`UnityEngine.ProBuilder.ProBuilderMesh`.</summary>
        public Type MeshType { get; }

        /// <summary>Labels of the ProBuilder members this version lacks (empty on the versions ucli knows).</summary>
        public IReadOnlyList<string> MissingMembers => _missing;

        /// <summary>The names ProBuilder's ShapeType enum accepts.</summary>
        public string[] ShapeTypeNames => _shapeTypeEnum == null ? new string[0] : Enum.GetNames(_shapeTypeEnum);

        /// <summary>ProBuilder's default material (the one its own shape tool assigns); null when unavailable.</summary>
        public Material DefaultMaterial => _defaultMaterial?.GetValue(null) as Material;

        private ProBuilderApi(Type meshType, Func<string, string, Type> find)
        {
            _find = find;
            MeshType = meshType;
            _faceType = CoreType("Face");
            _edgeType = CoreType("Edge");
            _pivotType = CoreType("PivotLocation");
            _shapeTypeEnum = CoreType("ShapeType");
            _extrudeMethodEnum = CoreType("ExtrudeMethod");
            _axisEnum = CoreType("Axis");
            _shapeGenerator = CoreType("ShapeGenerator");
            var smoothing = CoreType("Smoothing");
            var builtinMaterials = CoreType("BuiltinMaterials");
            var extrude = OpsType("ExtrudeElements");
            var bevel = OpsType("Bevel");
            var delete = OpsType("DeleteElements");
            var append = OpsType("AppendElements");
            var connect = OpsType("ConnectElements");
            var merge = OpsType("MergeElements");
            var combine = OpsType("CombineMeshes");
            var vertexEditing = OpsType("VertexEditing");
            var selection = OpsType("ElementSelection");
            var validation = OpsType("MeshValidation");
            var importer = OpsType("MeshImporter");
            var importSettings = OpsType("MeshImportSettings");
            var editorMeshUtility = Lookup("UnityEditor.ProBuilder.EditorMeshUtility", EditorAssembly);

            _faceList = _faceType == null ? null : typeof(List<>).MakeGenericType(_faceType);
            _edgeList = _edgeType == null ? null : typeof(List<>).MakeGenericType(_edgeType);
            _faceArray = _faceType?.MakeArrayType();
            _meshList = typeof(List<>).MakeGenericType(meshType);
            var faces = Enumerable(_faceType);
            var edges = Enumerable(_edgeType);
            var faceIList = _faceType == null ? null : typeof(IList<>).MakeGenericType(_faceType);
            var edgeIList = _edgeType == null ? null : typeof(IList<>).MakeGenericType(_edgeType);

            _faces = Property(meshType, "faces", "ProBuilderMesh.faces");
            _positions = Property(meshType, "positions", "ProBuilderMesh.positions");
            _faceCount = Property(meshType, "faceCount", "ProBuilderMesh.faceCount");
            _vertexCount = Property(meshType, "vertexCount", "ProBuilderMesh.vertexCount");
            _sharedVertices = Property(meshType, "sharedVertices", "ProBuilderMesh.sharedVertices");
            _faceIndexes = Property(_faceType, "indexes", "Face.indexes");
            _faceEdges = Property(_faceType, "edges", "Face.edges");
            _smoothingGroup = Property(_faceType, "smoothingGroup", "Face.smoothingGroup");
            _manualUv = Property(_faceType, "manualUV", "Face.manualUV");
            _submeshIndex = Property(_faceType, "submeshIndex", "Face.submeshIndex");
            _faceUv = Property(_faceType, "uv", "Face.uv");
            _edgeA = Field(_edgeType, "a", "Edge.a");
            _edgeB = Field(_edgeType, "b", "Edge.b");
            _newEdge = Note(_edgeType?.GetConstructor(new[] { typeof(int), typeof(int) }), "Edge(int, int)");
            _defaultMaterial = builtinMaterials?.GetProperty("defaultMaterial", StaticPublic);

            _toMesh = Instance(meshType, "ToMesh", "ProBuilderMesh.ToMesh", typeof(MeshTopology));
            _refresh = Note(meshType.GetMethods(InstancePublic).FirstOrDefault(m => m.Name == "Refresh" && m.GetParameters().Length == 1), "ProBuilderMesh.Refresh");
            _optimize = Static(editorMeshUtility, "Optimize", "EditorMeshUtility.Optimize", meshType, typeof(bool));
            _reverseFace = Instance(_faceType, "Reverse", "Face.Reverse");
            _setMaterial = Instance(meshType, "SetMaterial", "ProBuilderMesh.SetMaterial", faces, typeof(Material));
            _setFaceColor = Instance(meshType, "SetFaceColor", "ProBuilderMesh.SetFaceColor", _faceType, typeof(Color));
            _refreshUv = Instance(meshType, "RefreshUV", "ProBuilderMesh.RefreshUV", faces);
            _createShape = Static(_shapeGenerator, "CreateShape", "ShapeGenerator.CreateShape", _shapeTypeEnum, _pivotType);
            _createFromPolygon = Static(append, "CreateShapeFromPolygon", "AppendElements.CreateShapeFromPolygon", meshType, typeof(IList<Vector3>), typeof(float), typeof(bool));
            _extrudeFaces = Static(extrude, "Extrude", "ExtrudeElements.Extrude(faces)", meshType, faces, _extrudeMethodEnum, typeof(float));
            _extrudeEdges = Static(extrude, "Extrude", "ExtrudeElements.Extrude(edges)", meshType, edges, typeof(float), typeof(bool), typeof(bool));
            _detachFaces = Static(extrude, "DetachFaces", "ExtrudeElements.DetachFaces", meshType, faces, typeof(bool));
            _bevelEdges = Static(bevel, "BevelEdges", "Bevel.BevelEdges", meshType, edgeIList, typeof(float));
            _deleteFaces = Static(delete, "DeleteFaces", "DeleteElements.DeleteFaces", meshType, typeof(IList<int>));
            _bridge = Static(append, "Bridge", "AppendElements.Bridge", meshType, _edgeType, _edgeType, typeof(bool));
            _createPolygon = Static(append, "CreatePolygon", "AppendElements.CreatePolygon", meshType, typeof(IList<int>), typeof(bool));
            _duplicateAndFlip = Static(append, "DuplicateAndFlip", "AppendElements.DuplicateAndFlip", meshType, _faceArray);
            _insertVertexOnEdge = Static(append, "InsertVertexOnEdge", "AppendElements.InsertVertexOnEdge", meshType, _edgeType, typeof(Vector3));
            _insertVertexInFace = Static(append, "InsertVertexInFace", "AppendElements.InsertVertexInFace", meshType, _faceType, typeof(Vector3));
            _appendVerticesToEdge = Static(append, "AppendVerticesToEdge", "AppendElements.AppendVerticesToEdge", meshType, edgeIList, typeof(int));
            _connectFaces = Static(connect, "Connect", "ConnectElements.Connect(faces)", meshType, faces);
            _connectEdges = Static(connect, "Connect", "ConnectElements.Connect(edges)", meshType, edges);
            _mergeFaces = Static(merge, "Merge", "MergeElements.Merge", meshType, faces);
            _combine = Static(combine, "Combine", "CombineMeshes.Combine", Enumerable(meshType), meshType);
            _mergeVertices = Static(vertexEditing, "MergeVertices", "VertexEditing.MergeVertices", meshType, typeof(int[]), typeof(bool));
            _weldVertices = Static(vertexEditing, "WeldVertices", "VertexEditing.WeldVertices", meshType, typeof(IEnumerable<int>), typeof(float));
            _splitVertices = Static(vertexEditing, "SplitVertices", "VertexEditing.SplitVertices", meshType, typeof(IEnumerable<int>));
            _growSelection = Static(selection, "GrowSelection", "ElementSelection.GrowSelection", meshType, faces, typeof(float));
            _floodSelection = Static(selection, "FloodSelection", "ElementSelection.FloodSelection", meshType, faceIList, typeof(float));
            _faceLoop = Static(selection, "GetFaceLoop", "ElementSelection.GetFaceLoop", meshType, _faceArray, typeof(bool));
            _applySmoothingGroups = Static(smoothing, "ApplySmoothingGroups", "Smoothing.ApplySmoothingGroups", meshType, faces, typeof(float));
            _removeDegenerateTriangles = Static(validation, "RemoveDegenerateTriangles", "MeshValidation.RemoveDegenerateTriangles", meshType, typeof(List<int>));
            _newImporter = Note(importer?.GetConstructor(new[] { typeof(Mesh), typeof(Material[]), meshType }), "MeshImporter(Mesh, Material[], ProBuilderMesh)");
            _import = Instance(importer, "Import", "MeshImporter.Import", importSettings);
        }

        /// <summary>The API built from the types <paramref name="find"/> (full name, assembly) returns; null without ProBuilderMesh.</summary>
        internal static ProBuilderApi Load(Func<string, string, Type> find)
        {
            var meshType = find(Core + "ProBuilderMesh", RuntimeAssembly);
            return meshType == null ? null : new ProBuilderApi(meshType, find);
        }

        /// <summary>Test seam: types come from <paramref name="find"/> until the returned scope is disposed.</summary>
        internal static IDisposable UseFinder(Func<string, string, Type> find) => new FinderScope(find);

        // ---- mesh and its elements ----

        /// <summary>
        /// The target's mesh component, or a real null: in the Editor a missing component comes back as Unity's "fake
        /// null" object, which `??` treats as present.
        /// </summary>
        public Component MeshOf(GameObject go)
        {
            if (go == null) return null;
            var mesh = go.GetComponent(MeshType);
            return mesh != null ? mesh : null;
        }

        public Component AddMesh(GameObject go) => Undo.AddComponent(go, MeshType);

        public int FaceCount(Component mesh) => (int)Get(_faceCount, mesh, "ProBuilderMesh.faceCount");

        public int VertexCount(Component mesh) => (int)Get(_vertexCount, mesh, "ProBuilderMesh.vertexCount");

        /// <summary>The mesh's live Face objects, in face-index order.</summary>
        public List<object> Faces(Component mesh) => ((IEnumerable)Get(_faces, mesh, "ProBuilderMesh.faces")).Cast<object>().ToList();

        public List<Vector3> Positions(Component mesh) => new List<Vector3>((IEnumerable<Vector3>)Get(_positions, mesh, "ProBuilderMesh.positions"));

        public void SetPositions(Component mesh, IList<Vector3> positions) => Require(_positions, "ProBuilderMesh.positions").SetValue(mesh, new List<Vector3>(positions));

        /// <summary>The vertex indexes of each shared-vertex group (vertices at one position).</summary>
        public List<int[]> SharedVertexGroups(Component mesh) =>
            ((IEnumerable)Get(_sharedVertices, mesh, "ProBuilderMesh.sharedVertices")).Cast<IEnumerable>().Select(group => group.Cast<int>().ToArray()).ToList();

        public IList<int> FaceIndexes(object face) => ((IEnumerable<int>)Get(_faceIndexes, face, "Face.indexes")).ToList();

        public List<(int a, int b)> FaceEdges(object face) => ((IEnumerable)Get(_faceEdges, face, "Face.edges")).Cast<object>().Select(EdgeEnds).ToList();

        public int SmoothingGroup(object face) => (int)Get(_smoothingGroup, face, "Face.smoothingGroup");

        public void SetSmoothingGroup(object face, int group) => Require(_smoothingGroup, "Face.smoothingGroup").SetValue(face, group);

        public bool ManualUv(object face) => (bool)Get(_manualUv, face, "Face.manualUV");

        public int SubmeshIndex(object face) => (int)Get(_submeshIndex, face, "Face.submeshIndex");

        public void SetSubmeshIndex(object face, int index) => Require(_submeshIndex, "Face.submeshIndex").SetValue(face, index);

        public void ReverseFace(object face) => Call(_reverseFace, "Face.Reverse", face);

        /// <summary>Changes the given auto-UV settings of a face (null leaves a setting as it is).</summary>
        public void SetUv(object face, Vector2? scale, Vector2? offset, float? rotation, bool? flipU, bool? flipV)
        {
            var settings = Get(_faceUv, face, "Face.uv");
            var type = settings.GetType();
            SetMember(type, settings, "scale", scale);
            SetMember(type, settings, "offset", offset);
            SetMember(type, settings, "rotation", rotation);
            SetMember(type, settings, "flipU", flipU);
            SetMember(type, settings, "flipV", flipV);
            Require(_faceUv, "Face.uv").SetValue(face, settings);
        }

        public object NewEdge(int a, int b) => Require(_newEdge, "Edge(int, int)").Invoke(new object[] { a, b });

        public object NewEdge((int a, int b) ends) => NewEdge(ends.a, ends.b);

        public (int a, int b) EdgeEnds(object edge) => ((int)Get(_edgeA, edge, "Edge.a"), (int)Get(_edgeB, edge, "Edge.b"));

        /// <summary>Rebuilds the Unity mesh from the ProBuilder data, the way ProBuilder's own tools finish an edit.</summary>
        public void Rebuild(Component mesh)
        {
            Call(_toMesh, "ProBuilderMesh.ToMesh", mesh, MeshTopology.Triangles);
            Call(_refresh, "ProBuilderMesh.Refresh", mesh, RefreshAll());
            if (_optimize != null) Call(_optimize, "EditorMeshUtility.Optimize", null, mesh, false);
        }

        // ---- creation ----

        /// <summary>A shape from ProBuilder's sized generator <paramref name="call"/> names (pivot at the center).</summary>
        public Component Generate(ProBuilderShapeCall call)
        {
            var args = new List<object> { PivotCenter() };
            args.AddRange(call.Args);
            if (call.Axis.HasValue) args.Add(Enum.ToObject(Require(_axisEnum, "Axis"), call.Axis.Value));
            var types = args.Select(arg => arg.GetType()).ToArray();
            var key = call.Method + "(" + string.Join(",", types.Select(t => t.Name)) + ")";
            if (!_generators.TryGetValue(key, out var method))
            {
                method = _shapeGenerator?.GetMethod(call.Method, StaticPublic, null, types, null);
                _generators[key] = method;
            }
            return (Component)Call(method, "ShapeGenerator." + call.Method, null, args.ToArray());
        }

        /// <summary>ProBuilder's default shape of a ShapeType name (any case); false when the name is not one.</summary>
        public bool TryCreateDefaultShape(string shapeType, out Component mesh)
        {
            mesh = null;
            var name = ShapeTypeNames.FirstOrDefault(n => string.Equals(n, shapeType, StringComparison.OrdinalIgnoreCase));
            if (name == null) return false;
            mesh = (Component)Call(_createShape, "ShapeGenerator.CreateShape", null, Enum.Parse(_shapeTypeEnum, name), PivotCenter());
            return true;
        }

        public void CreateFromPolygon(Component mesh, IList<Vector3> points, float extrude, bool flipNormals) =>
            Call(_createFromPolygon, "AppendElements.CreateShapeFromPolygon", null, mesh, points, extrude, flipNormals);

        /// <summary>Fills <paramref name="mesh"/> from a Unity mesh and its materials (ProBuilder's "ProBuilderize").</summary>
        public void Import(Component mesh, Mesh source, Material[] materials)
        {
            var importer = Require(_newImporter, "MeshImporter(Mesh, Material[], ProBuilderMesh)").Invoke(new object[] { source, materials, mesh });
            Call(_import, "MeshImporter.Import", importer, new object[] { null });
        }

        // ---- operations (faces / edges are the live objects from Faces and NewEdge) ----

        /// <summary>The ExtrudeMethod value named <paramref name="name"/> (any case); false when there is none.</summary>
        public bool TryExtrudeMethod(string name, out object method)
        {
            method = null;
            var found = Enum.GetNames(Require(_extrudeMethodEnum, "ExtrudeMethod")).FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            if (found == null) return false;
            method = Enum.Parse(_extrudeMethodEnum, found);
            return true;
        }

        public void ExtrudeFaces(Component mesh, IEnumerable<object> faces, object method, float distance) =>
            Call(_extrudeFaces, "ExtrudeElements.Extrude(faces)", null, mesh, FaceList(faces), method, distance);

        public void ExtrudeEdges(Component mesh, IEnumerable<object> edges, float distance, bool asGroup) =>
            Call(_extrudeEdges, "ExtrudeElements.Extrude(edges)", null, mesh, EdgeList(edges), distance, asGroup, true);

        public void DetachFaces(Component mesh, IEnumerable<object> faces, bool deleteSource) =>
            Call(_detachFaces, "ExtrudeElements.DetachFaces", null, mesh, FaceList(faces), deleteSource);

        public void BevelEdges(Component mesh, IEnumerable<object> edges, float amount) =>
            Call(_bevelEdges, "Bevel.BevelEdges", null, mesh, EdgeList(edges), amount);

        public void DeleteFaces(Component mesh, IList<int> faceIndexes) =>
            Call(_deleteFaces, "DeleteElements.DeleteFaces", null, mesh, new List<int>(faceIndexes));

        /// <summary>True when ProBuilder built the bridging face.</summary>
        public bool Bridge(Component mesh, object edgeA, object edgeB, bool allowNonManifold) =>
            Call(_bridge, "AppendElements.Bridge", null, mesh, edgeA, edgeB, allowNonManifold) != null;

        /// <summary>True when ProBuilder built the face.</summary>
        public bool CreatePolygon(Component mesh, IList<int> vertexIndexes, bool unordered) =>
            Call(_createPolygon, "AppendElements.CreatePolygon", null, mesh, new List<int>(vertexIndexes), unordered) != null;

        public void DuplicateAndFlip(Component mesh, IEnumerable<object> faces) =>
            Call(_duplicateAndFlip, "AppendElements.DuplicateAndFlip", null, mesh, FaceArray(faces));

        public void InsertVertexOnEdge(Component mesh, object edge, Vector3 point) =>
            Call(_insertVertexOnEdge, "AppendElements.InsertVertexOnEdge", null, mesh, edge, point);

        public void InsertVertexInFace(Component mesh, object face, Vector3 point) =>
            Call(_insertVertexInFace, "AppendElements.InsertVertexInFace", null, mesh, face, point);

        public void AppendVerticesToEdge(Component mesh, IEnumerable<object> edges, int count) =>
            Call(_appendVerticesToEdge, "AppendElements.AppendVerticesToEdge", null, mesh, EdgeList(edges), count);

        public void ConnectFaces(Component mesh, IEnumerable<object> faces) =>
            Call(_connectFaces, "ConnectElements.Connect(faces)", null, mesh, FaceList(faces));

        public void ConnectEdges(Component mesh, IEnumerable<object> edges) =>
            Call(_connectEdges, "ConnectElements.Connect(edges)", null, mesh, EdgeList(edges));

        public void MergeFaces(Component mesh, IEnumerable<object> faces) =>
            Call(_mergeFaces, "MergeElements.Merge", null, mesh, FaceList(faces));

        /// <summary>Merges the geometry of every mesh into <paramref name="target"/> (one of them); the others stay as they are.</summary>
        public void Combine(IEnumerable<Component> meshes, Component target)
        {
            var list = (IList)Activator.CreateInstance(_meshList);
            foreach (var mesh in meshes) list.Add(mesh);
            Call(_combine, "CombineMeshes.Combine", null, list, target);
        }

        /// <summary>The index the merged vertices collapsed to.</summary>
        public int MergeVertices(Component mesh, int[] indexes, bool collapseToFirst) =>
            (int)Call(_mergeVertices, "VertexEditing.MergeVertices", null, mesh, indexes, collapseToFirst);

        /// <summary>The welded vertices' new indexes.</summary>
        public int[] WeldVertices(Component mesh, IList<int> indexes, float radius) =>
            Call(_weldVertices, "VertexEditing.WeldVertices", null, mesh, new List<int>(indexes), radius) as int[] ?? new int[0];

        public void SplitVertices(Component mesh, IList<int> indexes) =>
            Call(_splitVertices, "VertexEditing.SplitVertices", null, mesh, new List<int>(indexes));

        public IEnumerable<object> GrowSelection(Component mesh, IEnumerable<object> seeds, float maxAngle) =>
            ((IEnumerable)Call(_growSelection, "ElementSelection.GrowSelection", null, mesh, FaceList(seeds), maxAngle)).Cast<object>();

        public IEnumerable<object> FloodSelection(Component mesh, IEnumerable<object> seeds, float maxAngle) =>
            ((IEnumerable)Call(_floodSelection, "ElementSelection.FloodSelection", null, mesh, FaceList(seeds), maxAngle)).Cast<object>();

        public IEnumerable<object> FaceLoop(Component mesh, IEnumerable<object> seeds, bool ring) =>
            ((IEnumerable)Call(_faceLoop, "ElementSelection.GetFaceLoop", null, mesh, FaceArray(seeds), ring)).Cast<object>();

        public void SetMaterial(Component mesh, IEnumerable<object> faces, Material material) =>
            Call(_setMaterial, "ProBuilderMesh.SetMaterial", mesh, FaceList(faces), material);

        public void SetFaceColor(Component mesh, object face, Color color) =>
            Call(_setFaceColor, "ProBuilderMesh.SetFaceColor", mesh, face, color);

        public void RefreshUv(Component mesh) => Call(_refreshUv, "ProBuilderMesh.RefreshUV", mesh, FaceList(Faces(mesh)));

        public void ApplySmoothingGroups(Component mesh, IEnumerable<object> faces, float angle) =>
            Call(_applySmoothingGroups, "Smoothing.ApplySmoothingGroups", null, mesh, FaceList(faces), angle);

        public void RemoveDegenerateTriangles(Component mesh) =>
            Call(_removeDegenerateTriangles, "MeshValidation.RemoveDegenerateTriangles", null, mesh, new List<int>());

        // ---- resolution ----

        private Type CoreType(string name) => Lookup(Core + name, RuntimeAssembly);

        private Type OpsType(string name) => Lookup(MeshOps + name, RuntimeAssembly);

        private Type Lookup(string fullName, string assembly) => Note(_find(fullName, assembly), fullName);

        private T Note<T>(T member, string label) where T : class
        {
            if (member == null) _missing.Add(label);
            return member;
        }

        private PropertyInfo Property(Type owner, string name, string label) => Note(owner?.GetProperty(name, InstancePublic), label);

        private FieldInfo Field(Type owner, string name, string label) => Note(owner?.GetField(name, InstancePublic), label);

        private MethodInfo Instance(Type owner, string name, string label, params Type[] parameters) =>
            Note(parameters.Any(p => p == null) ? null : owner?.GetMethod(name, InstancePublic, null, parameters, null), label);

        private MethodInfo Static(Type owner, string name, string label, params Type[] parameters) =>
            Note(parameters.Any(p => p == null) ? null : owner?.GetMethod(name, StaticPublic, null, parameters, null), label);

        private static Type Enumerable(Type element) => element == null ? null : typeof(IEnumerable<>).MakeGenericType(element);

        /// <summary>The RefreshMask that refreshes everything (Refresh's default).</summary>
        private object RefreshAll()
        {
            var mask = Require(_refresh, "ProBuilderMesh.Refresh").GetParameters()[0].ParameterType;
            return mask.IsEnum ? Enum.Parse(mask, "All") : _refresh.GetParameters()[0].DefaultValue;
        }

        private object PivotCenter() => Enum.ToObject(Require(_pivotType, "PivotLocation"), 0);

        private IList FaceList(IEnumerable<object> faces) => Fill((IList)Activator.CreateInstance(Require(_faceList, "Face")), faces);

        private IList EdgeList(IEnumerable<object> edges) => Fill((IList)Activator.CreateInstance(Require(_edgeList, "Edge")), edges);

        private Array FaceArray(IEnumerable<object> faces)
        {
            var items = faces.ToList();
            var array = Array.CreateInstance(Require(_faceType, "Face"), items.Count);
            for (var i = 0; i < items.Count; i++) array.SetValue(items[i], i);
            return array;
        }

        private static IList Fill(IList list, IEnumerable<object> items)
        {
            foreach (var item in items) list.Add(item);
            return list;
        }

        private static void SetMember<T>(Type type, object target, string name, T? value) where T : struct
        {
            if (!value.HasValue) return;
            var property = type.GetProperty(name, InstancePublic);
            if (property != null && property.CanWrite)
            {
                property.SetValue(target, value.Value);
                return;
            }
            var field = type.GetField(name, InstancePublic);
            if (field == null) throw new ProBuilderError($"ProBuilder AutoUnwrapSettings.{name} not found.");
            field.SetValue(target, value.Value);
        }

        private static object Get(PropertyInfo property, object target, string label) => Require(property, label).GetValue(target);

        private static object Get(FieldInfo field, object target, string label) => Require(field, label).GetValue(target);

        private static T Require<T>(T member, string label) where T : class =>
            member ?? throw new ProBuilderError($"ProBuilder {label} not found (this version of {PackageId} lacks it).");

        private static object Call(MethodInfo method, string label, object target, params object[] args)
        {
            try
            {
                return Require(method, label).Invoke(target, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw new ProBuilderError($"{label} failed: {ex.InnerException.Message}", ex.InnerException);
            }
        }

        private sealed class FinderScope : IDisposable
        {
            private readonly Func<string, string, Type> _previous;

            public FinderScope(Func<string, string, Type> find)
            {
                _previous = s_find;
                Reset(find);
            }

            public void Dispose() => Reset(_previous);

            private static void Reset(Func<string, string, Type> find)
            {
                s_find = find;
                s_current = null;
                s_loaded = false;
            }
        }
    }
}
