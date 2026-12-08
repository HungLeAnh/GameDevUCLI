using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `phys validate`: scans the open scenes (or one `target`) for physics setup problems and answers a page of warnings
    /// with a per-category count. A category counts every finding, also those on other pages.
    /// </summary>
    internal static class ValidateOps
    {
        public const string NonConvexMesh = "non_convex_mesh";
        public const string MissingRigidbody = "missing_rigidbody";
        public const string NonUniformScale = "non_uniform_scale";
        public const string FastObjectDiscrete = "fast_object_discrete";
        public const string MissingPhysicsMaterial = "missing_physics_material";
        public const string CollisionMatrix = "collision_matrix";
        public const string Mixed2D3D = "mixed_2d_3d";

        public const int DefaultPageSize = 50;

        private static readonly string[] Categories =
        {
            NonConvexMesh, MissingRigidbody, NonUniformScale, FastObjectDiscrete, MissingPhysicsMaterial, CollisionMatrix, Mixed2D3D,
        };

        private static readonly string[] FastNames = { "bullet", "projectile", "fast" };

        /// <summary>`target`, `search_method`, `dimension` (3d|2d|both, default both), `page_size`, `cursor`.</summary>
        public static UcliToolResult Run(JObject p)
        {
            var dimension = PhysicsParams.Dimension(p, "both");
            var target = ParamReader.TextOf(p, "target");
            var pageSize = ParamReader.IntOf(p, "page_size") ?? DefaultPageSize;
            var cursor = ParamReader.IntOf(p, "cursor") ?? 0;

            var warnings = new List<string>();
            var counts = Categories.ToDictionary(category => category, category => 0);
            var scanned = 0;
            if (!string.IsNullOrEmpty(target))
            {
                var go = PhysicsParams.FindTarget(p);
                if (go == null) return UcliToolResult.Fail($"Target GameObject '{target}' not found.");
                Check(go, dimension, warnings, counts);
                scanned = 1;
            }
            else
            {
                foreach (var go in TargetResolver.AllObjects(true))
                {
                    Check(go, dimension, warnings, counts);
                    scanned++;
                }
                if (dimension != PhysicsParams.Dim2D) CheckCollisionMatrix(warnings, counts);
            }

            var total = warnings.Count;
            var start = Math.Min(cursor, total);
            var page = new JArray(warnings.Skip(start).Take(pageSize).Cast<object>().ToArray());
            var summary = new JObject();
            foreach (var category in Categories) summary[category] = counts[category];
            int? next = start + pageSize < total ? start + pageSize : (int?)null;

            return UcliToolResult.Ok(new JObject
            {
                ["warnings"] = page,
                ["warning_count"] = total,
                ["objects_scanned"] = scanned,
                ["page_size"] = pageSize,
                ["cursor"] = start,
                ["next_cursor"] = next,
                ["summary"] = summary,
            }, total == 0 ? $"No physics warnings found ({scanned} object(s) scanned)." : $"Found {total} warning(s) across {scanned} object(s).");
        }

        private static void Check(GameObject go, string dimension, List<string> warnings, Dictionary<string, int> counts)
        {
            var check3D = dimension == PhysicsParams.Dim3D || dimension == "both";
            var check2D = dimension == PhysicsParams.Dim2D || dimension == "both";
            var body = go.GetComponent<Rigidbody>();

            if (check3D && body != null && !body.isKinematic)
            {
                foreach (var mesh in go.GetComponents<MeshCollider>().Where(mesh => !mesh.convex))
                {
                    warnings.Add($"MeshCollider on '{go.name}' must be Convex for non-kinematic Rigidbody.");
                    counts[NonConvexMesh]++;
                }
            }

            if (check3D && go.GetComponents<Collider>().Length > 0 && body == null && !go.isStatic) ColliderWithoutBody(go, "Collider", "Rigidbody", warnings, counts);
            if (check2D && go.GetComponents<Collider2D>().Length > 0 && go.GetComponent<Rigidbody2D>() == null && !go.isStatic) ColliderWithoutBody(go, "Collider2D", "Rigidbody2D", warnings, counts);

            var scale = go.transform.lossyScale;
            if ((go.GetComponent<Collider>() != null || go.GetComponent<Collider2D>() != null)
                && (Mathf.Abs(scale.x - scale.y) > 0.01f || Mathf.Abs(scale.y - scale.z) > 0.01f))
            {
                warnings.Add($"'{go.name}' has non-uniform scale ({scale.x:F2}, {scale.y:F2}, {scale.z:F2}) which degrades physics performance.");
                counts[NonUniformScale]++;
            }

            if (check3D && body != null && body.collisionDetectionMode == CollisionDetectionMode.Discrete)
            {
                var lower = go.name.ToLowerInvariant();
                if (FastNames.Any(lower.Contains))
                {
                    warnings.Add($"'{go.name}' uses Discrete collision detection but appears to be a fast-moving object. Consider ContinuousDynamic.");
                    counts[FastObjectDiscrete]++;
                }
            }

            if (check3D)
            {
                foreach (var collider in go.GetComponents<Collider>().Where(collider => collider.sharedMaterial == null))
                {
                    warnings.Add($"[Info] Collider ({collider.GetType().Name}) on '{go.name}' has no physics material (using defaults).");
                    counts[MissingPhysicsMaterial]++;
                }
            }
            if (check2D)
            {
                foreach (var collider in go.GetComponents<Collider2D>().Where(collider => collider.sharedMaterial == null))
                {
                    warnings.Add($"[Info] Collider2D ({collider.GetType().Name}) on '{go.name}' has no physics material (using defaults).");
                    counts[MissingPhysicsMaterial]++;
                }
            }

            if (dimension == "both") CheckMixed(go, warnings, counts);
        }

        private static void ColliderWithoutBody(GameObject go, string collider, string body, List<string> warnings, Dictionary<string, int> counts)
        {
            warnings.Add(HasAnimator(go)
                ? $"'{go.name}' has a {collider} but no {body}. Moving it via Transform causes broadphase rebuild every frame."
                : $"[Info] '{go.name}' has a {collider} but no {body}. This is fine if the object isn't moved at runtime.");
            counts[MissingRigidbody]++;
        }

        private static void CheckMixed(GameObject go, List<string> warnings, Dictionary<string, int> counts)
        {
            var colliders3D = go.GetComponents<Collider>();
            var colliders2D = go.GetComponents<Collider2D>();
            var has3D = go.GetComponent<Rigidbody>() != null || colliders3D.Length > 0;
            var has2D = go.GetComponent<Rigidbody2D>() != null || colliders2D.Length > 0;
            if (!has3D || !has2D) return;

            var names3D = new List<string>();
            if (go.GetComponent<Rigidbody>() != null) names3D.Add("Rigidbody");
            names3D.AddRange(colliders3D.Select(collider => collider.GetType().Name));
            var names2D = new List<string>();
            if (go.GetComponent<Rigidbody2D>() != null) names2D.Add("Rigidbody2D");
            names2D.AddRange(colliders2D.Select(collider => collider.GetType().Name));
            warnings.Add($"'{go.name}' has both 3D ({string.Join(", ", names3D)}) and 2D ({string.Join(", ", names2D)}) physics components.");
            counts[Mixed2D3D]++;
        }

        private static bool HasAnimator(GameObject go) => go.GetComponentInParent<Animator>(true) != null;

        private static void CheckCollisionMatrix(List<string> warnings, Dictionary<string, int> counts)
        {
            var layers = Enumerable.Range(0, 32).Where(index => !string.IsNullOrEmpty(LayerMask.LayerToName(index))).ToList();
            var allCollide = layers.All(a => layers.Where(b => b <= a).All(b => !Physics.GetIgnoreLayerCollision(a, b)));
            if (!allCollide || layers.Count <= 2) return;
            warnings.Add("All layers are set to collide with all other layers. Consider disabling unused layer pairs for performance.");
            counts[CollisionMatrix]++;
        }
    }
}
