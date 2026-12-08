using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// How every pb handler runs: `pb needs com.unity.probuilder` without the package, the target mesh resolved for the
    /// mesh commands, and any failure (a bad value, a ProBuilder exception) turned into a tool error with its message.
    /// </summary>
    internal static class ProBuilderRun
    {
        public const string TargetNotFound = "Target GameObject not found.";

        public static UcliToolResult WithApi(JObject request, Func<ProBuilderApi, ProBuilderParams, UcliToolResult> op)
        {
            var api = ProBuilderApi.Current;
            if (api == null) return UcliToolResult.Fail(ProBuilderApi.NotInstalled);
            try
            {
                return op(api, new ProBuilderParams(request));
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail(ex.Message);
            }
        }

        /// <summary>Runs <paramref name="op"/> on the ProBuilderMesh of the request's `target` (searched by `searchMethod`).</summary>
        public static UcliToolResult OnMesh(JObject request, Func<ProBuilderApi, Component, ProBuilderParams, UcliToolResult> op) =>
            WithApi(request, (api, p) => op(api, Mesh(api, p.Target, p.SearchMethod), p));

        /// <summary>The ProBuilderMesh of a target; throws when the target or its mesh is missing.</summary>
        public static Component Mesh(ProBuilderApi api, string target, string searchMethod)
        {
            var go = TargetResolver.FindTarget(target, searchMethod);
            if (go == null) throw new ProBuilderError(TargetNotFound);
            return api.MeshOf(go) ?? throw new ProBuilderError($"GameObject '{go.name}' does not have a ProBuilderMesh component.");
        }

        /// <summary>The faces at <paramref name="indices"/>, or every face when none are given.</summary>
        public static List<object> Faces(ProBuilderApi api, Component mesh, int[] indices)
        {
            var all = api.Faces(mesh);
            if (indices == null) return all;
            foreach (var index in indices)
            {
                if (index < 0 || index >= all.Count) throw new ProBuilderError($"Face index {index} out of range (0-{all.Count - 1}).");
            }
            return indices.Select(index => all[index]).ToList();
        }

        /// <summary>
        /// The edges a request names: `edges` as vertex pairs (`[[a,b],...]` or `[{a,b},...]`), else `edgeIndices` into the
        /// mesh's unique edges (the order `get-mesh-info include=edges` lists them in).
        /// </summary>
        public static List<object> Edges(ProBuilderApi api, Component mesh, ProBuilderParams p)
        {
            if (p.Get("edges") is JArray pairs) return pairs.Select(pair => api.NewEdge(ProBuilderParams.EdgePair(pair, "edges"))).ToList();
            var indices = p.Ints("edgeIndices");
            if (indices == null) throw new ProBuilderError("edgeIndices or edges parameter is required.");
            var unique = UniqueEdges(api, mesh);
            var edges = new List<object>();
            foreach (var index in indices)
            {
                if (index < 0 || index >= unique.Count) throw new ProBuilderError($"Edge index {index} out of range (0-{unique.Count - 1}).");
                edges.Add(api.NewEdge(unique[index]));
            }
            return edges;
        }

        /// <summary>The mesh's edges once each (an edge two faces share is listed for the first).</summary>
        public static List<(int a, int b)> UniqueEdges(ProBuilderApi api, Component mesh) =>
            ProBuilderGeometry.UniqueEdges(api.Faces(mesh).Select(face => (IList<(int a, int b)>)api.FaceEdges(face)), api.SharedVertexGroups(mesh));

        /// <summary>A number as the reply messages write it (culture-independent).</summary>
        public static string Invariant(float value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>A vector as the replies write it: `[x, y, z]`, rounded to 4 decimals when asked.</summary>
        public static JArray Coordinates(Vector3 v, bool round = false) =>
            round ? new JArray(ProBuilderGeometry.Round(v.x), ProBuilderGeometry.Round(v.y), ProBuilderGeometry.Round(v.z)) : new JArray(v.x, v.y, v.z);
    }
}
