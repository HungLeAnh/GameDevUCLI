using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Mesh math on plain positions and vertex indexes (no ProBuilder types), for pb's info, checks and selection.</summary>
    internal static class ProBuilderGeometry
    {
        private const float Facing = 0.7f;
        private const float DegenerateArea = 1e-6f;

        private static readonly (Vector3 direction, string label)[] Labels =
        {
            (Vector3.up, "top"), (Vector3.down, "bottom"), (Vector3.forward, "front"), (Vector3.back, "back"), (Vector3.left, "left"), (Vector3.right, "right"),
        };

        /// <summary>The local normal of a face's first triangle; up when the face has no triangle.</summary>
        public static Vector3 FaceNormal(IList<Vector3> positions, IList<int> indexes)
        {
            if (positions == null || indexes == null || indexes.Count < 3) return Vector3.up;
            var p0 = positions[indexes[0]];
            return Vector3.Cross(positions[indexes[1]] - p0, positions[indexes[2]] - p0).normalized;
        }

        /// <summary>The local average of a face's indexed positions; null for a face without indexes.</summary>
        public static Vector3? FaceCenter(IList<Vector3> positions, IList<int> indexes)
        {
            if (positions == null || indexes == null || indexes.Count == 0) return null;
            var sum = Vector3.zero;
            foreach (var index in indexes) sum += positions[index];
            return sum / indexes.Count;
        }

        /// <summary>`top|bottom|front|back|left|right` for a normal within ~45 degrees of that axis; null otherwise.</summary>
        public static string DirectionLabel(Vector3 normal)
        {
            foreach (var (direction, label) in Labels)
            {
                if (Vector3.Dot(normal, direction) > Facing) return label;
            }
            return null;
        }

        /// <summary>The axis a `select-faces` direction names (`up`/`top`, `down`/`bottom`, `forward`/`front`, `back`/`backward`, `left`, `right`).</summary>
        public static Vector3? DirectionNamed(string name)
        {
            switch ((name ?? "").ToLowerInvariant())
            {
                case "up": case "top": return Vector3.up;
                case "down": case "bottom": return Vector3.down;
                case "forward": case "front": return Vector3.forward;
                case "back": case "backward": return Vector3.back;
                case "left": return Vector3.left;
                case "right": return Vector3.right;
                default: return null;
            }
        }

        /// <summary>Triangles (each face's indexes taken three at a time) whose area is next to zero.</summary>
        public static int DegenerateTriangles(IList<Vector3> positions, IEnumerable<IList<int>> faceIndexes)
        {
            var count = 0;
            foreach (var indexes in faceIndexes)
            {
                for (var i = 0; i + 2 < indexes.Count; i += 3)
                {
                    var p0 = positions[indexes[i]];
                    var area = Vector3.Cross(positions[indexes[i + 1]] - p0, positions[indexes[i + 2]] - p0).magnitude * 0.5f;
                    if (area < DegenerateArea) count++;
                }
            }
            return count;
        }

        /// <summary>How many of the <paramref name="vertexCount"/> vertices no face uses.</summary>
        public static int UnusedVertices(int vertexCount, IEnumerable<IList<int>> faceIndexes) =>
            vertexCount - faceIndexes.SelectMany(indexes => indexes).Distinct().Count();

        /// <summary>
        /// The mesh's edges once each, in face order: two edges are the same when their ends are in the same shared-vertex
        /// groups (vertices at one position), whatever their direction. Without groups, by their vertex indexes.
        /// </summary>
        public static List<(int a, int b)> UniqueEdges(IEnumerable<IList<(int a, int b)>> faceEdges, IEnumerable<int[]> sharedGroups)
        {
            var group = new Dictionary<int, int>();
            if (sharedGroups != null)
            {
                var number = 0;
                foreach (var members in sharedGroups)
                {
                    foreach (var vertex in members) group[vertex] = number;
                    number++;
                }
            }
            int Group(int vertex) => group.TryGetValue(vertex, out var found) ? found : vertex;

            var seen = new HashSet<(int, int)>();
            var unique = new List<(int a, int b)>();
            foreach (var edges in faceEdges)
            {
                foreach (var edge in edges)
                {
                    int ga = Group(edge.a), gb = Group(edge.b);
                    if (seen.Add((Math.Min(ga, gb), Math.Max(ga, gb)))) unique.Add(edge);
                }
            }
            return unique;
        }

        /// <summary>The middle of the positions' bounding box.</summary>
        public static Vector3 BoundsCenter(IList<Vector3> positions)
        {
            var min = positions[0];
            var max = positions[0];
            foreach (var position in positions)
            {
                min = Vector3.Min(min, position);
                max = Vector3.Max(max, position);
            }
            return (min + max) * 0.5f;
        }

        /// <summary>Rounded to 4 decimals, as the replies show coordinates.</summary>
        public static float Round(float value) => (float)Math.Round(value, 4);
    }
}
