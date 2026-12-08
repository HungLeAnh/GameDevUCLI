using System.Collections.Generic;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>The mesh math pb's info, validate and select commands use, on plain positions and indexes (no ProBuilder needed).</summary>
    public class ProBuilderGeometryTests
    {
        // A unit quad on the floor, wound so its normal points up, plus a vertex no face uses.
        private static readonly List<Vector3> Quad = new List<Vector3>
        {
            new Vector3(0, 0, 0), new Vector3(0, 0, 1), new Vector3(1, 0, 1), new Vector3(1, 0, 0), new Vector3(5, 5, 5),
        };

        private static readonly int[] QuadTriangles = { 0, 1, 2, 0, 2, 3 };

        [Test]
        public void TheNormalOfAFaceComesFromItsFirstTriangle()
        {
            Assert.AreEqual(Vector3.up, ProBuilderGeometry.FaceNormal(Quad, QuadTriangles));
        }

        [Test]
        public void AFaceWithoutATriangleCountsAsFacingUp()
        {
            Assert.AreEqual(Vector3.up, ProBuilderGeometry.FaceNormal(Quad, new[] { 0, 1 }));
        }

        [Test]
        public void TheCenterOfAFaceAveragesItsIndexes()
        {
            Assert.AreEqual(new Vector3(0.5f, 0, 0.5f), ProBuilderGeometry.FaceCenter(Quad, new[] { 0, 1, 2, 3 }));
            Assert.IsNull(ProBuilderGeometry.FaceCenter(Quad, new int[0]));
        }

        [Test]
        public void ANormalIsLabelledByTheAxisItIsClosestTo()
        {
            Assert.AreEqual("top", ProBuilderGeometry.DirectionLabel(Vector3.up));
            Assert.AreEqual("bottom", ProBuilderGeometry.DirectionLabel(Vector3.down));
            Assert.AreEqual("front", ProBuilderGeometry.DirectionLabel(Vector3.forward));
            Assert.AreEqual("back", ProBuilderGeometry.DirectionLabel(Vector3.back));
            Assert.AreEqual("left", ProBuilderGeometry.DirectionLabel(Vector3.left));
            Assert.AreEqual("right", ProBuilderGeometry.DirectionLabel(Vector3.right));
            // MCP's threshold is a dot product above 0.7: a 45-degree diagonal (0.707) still counts as its first axis,
            // a cube corner direction (0.577) matches none.
            Assert.AreEqual("top", ProBuilderGeometry.DirectionLabel(new Vector3(1, 1, 0).normalized));
            Assert.IsNull(ProBuilderGeometry.DirectionLabel(new Vector3(1, 1, 1).normalized));
        }

        [Test]
        public void ADirectionNameAndItsSynonymsGiveTheSameVector()
        {
            Assert.AreEqual(Vector3.up, ProBuilderGeometry.DirectionNamed("UP"));
            Assert.AreEqual(Vector3.up, ProBuilderGeometry.DirectionNamed("top"));
            Assert.AreEqual(Vector3.down, ProBuilderGeometry.DirectionNamed("bottom"));
            Assert.AreEqual(Vector3.forward, ProBuilderGeometry.DirectionNamed("front"));
            Assert.AreEqual(Vector3.back, ProBuilderGeometry.DirectionNamed("backward"));
            Assert.AreEqual(Vector3.right, ProBuilderGeometry.DirectionNamed("right"));
            Assert.IsNull(ProBuilderGeometry.DirectionNamed("sideways"));
        }

        [Test]
        public void ATriangleWithNoAreaIsDegenerate()
        {
            var positions = new List<Vector3>(Quad) { new Vector3(2, 0, 0) };
            var faces = new List<IList<int>> { QuadTriangles, new[] { 0, 3, 5 } };

            Assert.AreEqual(1, ProBuilderGeometry.DegenerateTriangles(positions, faces));
            Assert.AreEqual(0, ProBuilderGeometry.DegenerateTriangles(Quad, new List<IList<int>> { QuadTriangles }));
        }

        [Test]
        public void VerticesNoFaceUsesAreUnused()
        {
            Assert.AreEqual(1, ProBuilderGeometry.UnusedVertices(Quad.Count, new List<IList<int>> { QuadTriangles }));
        }

        [Test]
        public void AnEdgeTwoFacesShareThroughCoincidentVerticesIsListedOnce()
        {
            // Face 0 uses vertices 0-1-2-3, face 1 uses 4-5-6-7; vertices 1/4 and 2/7 sit at the same positions.
            var faceEdges = new List<IList<(int a, int b)>>
            {
                new List<(int, int)> { (0, 1), (1, 2), (2, 3), (3, 0) },
                new List<(int, int)> { (4, 5), (5, 6), (6, 7), (7, 4) },
            };
            var shared = new List<int[]> { new[] { 0 }, new[] { 1, 4 }, new[] { 2, 7 }, new[] { 3 }, new[] { 5 }, new[] { 6 } };

            var edges = ProBuilderGeometry.UniqueEdges(faceEdges, shared);

            CollectionAssert.AreEqual(new[] { (0, 1), (1, 2), (2, 3), (3, 0), (4, 5), (5, 6), (6, 7) }, edges);
        }

        [Test]
        public void WithoutSharedGroupsEdgesAreDeduplicatedByTheirIndexes()
        {
            var faceEdges = new List<IList<(int a, int b)>> { new List<(int, int)> { (0, 1), (1, 0), (1, 2) } };

            CollectionAssert.AreEqual(new[] { (0, 1), (1, 2) }, ProBuilderGeometry.UniqueEdges(faceEdges, null));
        }

        [Test]
        public void TheBoundsCenterIsHalfwayBetweenTheExtremes()
        {
            Assert.AreEqual(new Vector3(2.5f, 2.5f, 2.5f), ProBuilderGeometry.BoundsCenter(Quad));
        }

        [Test]
        public void ValuesAreRoundedToFourDecimals()
        {
            Assert.AreEqual(0.1235f, ProBuilderGeometry.Round(0.123456f));
        }
    }
}
