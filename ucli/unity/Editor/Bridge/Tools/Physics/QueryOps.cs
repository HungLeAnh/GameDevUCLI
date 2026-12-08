using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `phys raycast|raycast-all|linecast|shapecast|overlap`, 3D by default and 2D with `dimension=2d`. Each query syncs
    /// transforms first, so an object moved since the last physics step is where it now is. A hit is
    /// `{hit, point, normal, distance, gameObject, instanceID, collider_type}`; a miss is `{hit: false}`.
    /// </summary>
    internal static class QueryOps
    {
        /// <summary>`origin`, `direction`, `max_distance`, `layer_mask`, `query_trigger_interaction` -> the first collider hit.</summary>
        public static UcliToolResult Raycast(JObject p)
        {
            var dimension = PhysicsParams.Dimension(p);
            if (dimension != PhysicsParams.Dim2D && dimension != PhysicsParams.Dim3D) return UcliToolResult.Fail(PhysicsParams.InvalidDimension(dimension));
            var is2D = dimension == PhysicsParams.Dim2D;
            if (!Pair(p, "origin", "direction", is2D, "raycast", out var origin, out var direction, out var failure)) return failure;
            var maxDistance = PhysicsParams.Float(p, "max_distance") ?? Mathf.Infinity;
            var mask = PhysicsParams.Mask(p);

            if (is2D)
            {
                Physics2D.SyncTransforms();
                var hit2D = Physics2D.Raycast(PhysicsParams.ToVector2(origin), PhysicsParams.ToVector2(direction), maxDistance, mask);
                return Result2D(hit2D, "2D Raycast");
            }
            if (!TriggerInteraction(p, out var trigger, out failure)) return failure;
            Physics.SyncTransforms();
            var hit = Physics.Raycast(PhysicsParams.ToVector3(origin), PhysicsParams.ToVector3(direction), out var info, maxDistance, mask, trigger);
            return Result3D(hit, info, "Raycast");
        }

        /// <summary>`origin`, `direction`, `max_distance`, `layer_mask`, `query_trigger_interaction` -> every collider hit, nearest first.</summary>
        public static UcliToolResult RaycastAll(JObject p)
        {
            var dimension = PhysicsParams.Dimension(p);
            if (dimension != PhysicsParams.Dim2D && dimension != PhysicsParams.Dim3D) return UcliToolResult.Fail(PhysicsParams.InvalidDimension(dimension));
            var is2D = dimension == PhysicsParams.Dim2D;
            if (!Pair(p, "origin", "direction", is2D, "RaycastAll", out var origin, out var direction, out var failure)) return failure;
            var maxDistance = PhysicsParams.Float(p, "max_distance") ?? Mathf.Infinity;
            var mask = PhysicsParams.Mask(p);

            var hits = new JArray();
            if (is2D)
            {
                Physics2D.SyncTransforms();
                foreach (var hit in Physics2D.RaycastAll(PhysicsParams.ToVector2(origin), PhysicsParams.ToVector2(direction), maxDistance, mask))
                {
                    hits.Add(HitFields(new JObject(), hit.point, hit.normal, hit.distance, hit.collider));
                }
            }
            else
            {
                if (!TriggerInteraction(p, out var trigger, out failure)) return failure;
                Physics.SyncTransforms();
                var all = Physics.RaycastAll(PhysicsParams.ToVector3(origin), PhysicsParams.ToVector3(direction), maxDistance, mask, trigger);
                Array.Sort(all, (a, b) => a.distance.CompareTo(b.distance));
                foreach (var hit in all) hits.Add(HitFields(new JObject(), hit.point, hit.normal, hit.distance, hit.collider));
            }
            return UcliToolResult.Ok(new JObject { ["hit_count"] = hits.Count, ["hits"] = hits }, $"RaycastAll found {hits.Count} hit(s).");
        }

        /// <summary>`start`, `end`, `layer_mask`, `query_trigger_interaction` -> the first collider on the segment.</summary>
        public static UcliToolResult Linecast(JObject p)
        {
            var dimension = PhysicsParams.Dimension(p);
            if (dimension != PhysicsParams.Dim2D && dimension != PhysicsParams.Dim3D) return UcliToolResult.Fail(PhysicsParams.InvalidDimension(dimension));
            var is2D = dimension == PhysicsParams.Dim2D;
            if (!Pair(p, "start", "end", is2D, "linecast", out var start, out var end, out var failure)) return failure;
            var mask = PhysicsParams.Mask(p);

            if (is2D)
            {
                Physics2D.SyncTransforms();
                return Result2D(Physics2D.Linecast(PhysicsParams.ToVector2(start), PhysicsParams.ToVector2(end), mask), "2D Linecast");
            }
            if (!TriggerInteraction(p, out var trigger, out failure)) return failure;
            Physics.SyncTransforms();
            var hit = Physics.Linecast(PhysicsParams.ToVector3(start), PhysicsParams.ToVector3(end), out var info, mask, trigger);
            return Result3D(hit, info, "Linecast");
        }

        /// <summary>`shape`, `size`, `origin`, `direction`, `max_distance` (and the shape's extras) -> the first collider the swept shape hits.</summary>
        public static UcliToolResult Shapecast(JObject p)
        {
            var dimension = PhysicsParams.Dimension(p);
            var shape = ParamReader.TextOf(p, "shape");
            if (string.IsNullOrEmpty(shape)) return UcliToolResult.Fail("'shape' parameter is required (sphere, box, capsule for 3D; circle, box, capsule for 2D).");
            if (dimension != PhysicsParams.Dim2D && dimension != PhysicsParams.Dim3D) return UcliToolResult.Fail(PhysicsParams.InvalidDimension(dimension));
            var is2D = dimension == PhysicsParams.Dim2D;
            if (!Pair(p, "origin", "direction", is2D, "shapecast", out var origin, out var direction, out var failure)) return failure;
            var maxDistance = PhysicsParams.Float(p, "max_distance") ?? Mathf.Infinity;
            var mask = PhysicsParams.Mask(p);
            var size = ParamReader.Structured(p, "size");
            if (size == null) return UcliToolResult.Fail("'size' parameter is required.");
            return is2D
                ? Shapecast2D(p, shape, size, origin, direction, maxDistance, mask)
                : Shapecast3D(p, shape, size, origin, direction, maxDistance, mask);
        }

        /// <summary>`shape`, `position`, `size`, `layer_mask` -> the colliders overlapping the shape.</summary>
        public static UcliToolResult Overlap(JObject p)
        {
            var dimension = PhysicsParams.Dimension(p);
            var shape = ParamReader.TextOf(p, "shape");
            if (string.IsNullOrEmpty(shape)) return UcliToolResult.Fail("'shape' parameter is required (sphere, box, capsule for 3D; circle, box, capsule for 2D).");
            var position = PhysicsParams.Components(p, "position");
            if (position == null) return UcliToolResult.Fail("'position' parameter is required (array of floats).");
            var size = ParamReader.Structured(p, "size");
            if (size == null) return UcliToolResult.Fail("'size' parameter is required.");
            var mask = PhysicsParams.Mask(p);
            if (dimension == PhysicsParams.Dim2D) return Overlap2D(shape, position, size, mask);
            if (dimension != PhysicsParams.Dim3D) return UcliToolResult.Fail(PhysicsParams.InvalidDimension(dimension));
            return Overlap3D(shape, position, size, mask);
        }

        private static UcliToolResult Shapecast3D(JObject p, string shape, JToken size, float[] originValues, float[] directionValues, float maxDistance, int mask)
        {
            if (!TriggerInteraction(p, out var trigger, out var failure)) return failure;
            var origin = PhysicsParams.ToVector3(originValues);
            var direction = PhysicsParams.ToVector3(directionValues);
            Physics.SyncTransforms();

            bool hit;
            RaycastHit info;
            switch (shape.ToLowerInvariant())
            {
                case "sphere":
                    hit = Physics.SphereCast(origin, size.Value<float>(), direction, out info, maxDistance, mask, trigger);
                    break;
                case "box":
                    var half = PhysicsParams.Components(size);
                    if (half == null || half.Length < 3) return UcliToolResult.Fail("3D box shapecast 'size' requires [halfX, halfY, halfZ].");
                    hit = Physics.BoxCast(origin, PhysicsParams.ToVector3(half), direction, out info, Quaternion.identity, maxDistance, mask, trigger);
                    break;
                case "capsule":
                    var radius = size.Value<float>();
                    var first = PhysicsParams.Components(p, "point1");
                    var second = PhysicsParams.Components(p, "point2");
                    Vector3 point1, point2;
                    if (first != null && first.Length >= 3 && second != null && second.Length >= 3)
                    {
                        point1 = PhysicsParams.ToVector3(first);
                        point2 = PhysicsParams.ToVector3(second);
                    }
                    else
                    {
                        CapsuleEnds(origin, radius, PhysicsParams.Float(p, "height") ?? 2f, ParamReader.IntOf(p, "capsule_direction") ?? 1, out point1, out point2);
                    }
                    hit = Physics.CapsuleCast(point1, point2, radius, direction, out info, maxDistance, mask, trigger);
                    break;
                default:
                    return UcliToolResult.Fail($"Unknown 3D shape: '{shape}'. Valid: sphere, box, capsule.");
            }
            return Result3D(hit, info, "Shapecast");
        }

        private static UcliToolResult Shapecast2D(JObject p, string shape, JToken size, float[] originValues, float[] directionValues, float maxDistance, int mask)
        {
            var origin = PhysicsParams.ToVector2(originValues);
            var direction = PhysicsParams.ToVector2(directionValues);
            var angle = PhysicsParams.Float(p, "angle") ?? 0f;
            Physics2D.SyncTransforms();

            RaycastHit2D hit;
            switch (shape.ToLowerInvariant())
            {
                case "circle":
                    hit = Physics2D.CircleCast(origin, size.Value<float>(), direction, maxDistance, mask);
                    break;
                case "box":
                    var box = PhysicsParams.Components(size);
                    if (box == null || box.Length < 2) return UcliToolResult.Fail("2D box shapecast 'size' requires [width, height].");
                    hit = Physics2D.BoxCast(origin, PhysicsParams.ToVector2(box), angle, direction, maxDistance, mask);
                    break;
                case "capsule":
                    if (!(size is JObject capsule)) return UcliToolResult.Fail("2D capsule shapecast 'size' requires {width, height, direction}.");
                    hit = Physics2D.CapsuleCast(origin, CapsuleSize2D(capsule), CapsuleDirection(capsule), angle, direction, maxDistance, mask);
                    break;
                default:
                    return UcliToolResult.Fail($"Unknown 2D shape: '{shape}'. Valid: circle, box, capsule.");
            }
            return Result2D(hit, "2D Shapecast");
        }

        private static UcliToolResult Overlap3D(string shape, float[] positionValues, JToken size, int mask)
        {
            if (positionValues.Length < 3) return UcliToolResult.Fail("3D overlap 'position' requires [x, y, z].");
            var position = PhysicsParams.ToVector3(positionValues);
            Physics.SyncTransforms();

            Collider[] found;
            switch (shape.ToLowerInvariant())
            {
                case "sphere":
                    found = Physics.OverlapSphere(position, size.Value<float>(), mask);
                    break;
                case "box":
                    var half = PhysicsParams.Components(size);
                    if (half == null || half.Length < 3) return UcliToolResult.Fail("3D box overlap 'size' requires [halfX, halfY, halfZ].");
                    found = Physics.OverlapBox(position, PhysicsParams.ToVector3(half), Quaternion.identity, mask);
                    break;
                case "capsule":
                    if (!(size is JObject capsule)) return UcliToolResult.Fail("3D capsule overlap 'size' requires {radius, height, direction}.");
                    var radius = capsule["radius"]?.Value<float>() ?? 0.5f;
                    CapsuleEnds(position, radius, capsule["height"]?.Value<float>() ?? 2f, capsule["direction"]?.Value<int>() ?? 1, out var point1, out var point2);
                    found = Physics.OverlapCapsule(point1, point2, radius, mask);
                    break;
                default:
                    return UcliToolResult.Fail($"Unknown 3D shape: '{shape}'. Valid: sphere, box, capsule.");
            }

            var colliders = new JArray();
            foreach (var collider in found) colliders.Add(ColliderFields(collider));
            return OverlapResult(colliders, "3D");
        }

        private static UcliToolResult Overlap2D(string shape, float[] positionValues, JToken size, int mask)
        {
            if (positionValues.Length < 2) return UcliToolResult.Fail("2D overlap 'position' requires [x, y].");
            var position = PhysicsParams.ToVector2(positionValues);
            Physics2D.SyncTransforms();

            Collider2D[] found;
            switch (shape.ToLowerInvariant())
            {
                case "circle":
                    found = Physics2D.OverlapCircleAll(position, size.Value<float>(), mask);
                    break;
                case "box":
                    var box = PhysicsParams.Components(size);
                    if (box == null || box.Length < 2) return UcliToolResult.Fail("2D box overlap 'size' requires [width, height].");
                    found = Physics2D.OverlapBoxAll(position, PhysicsParams.ToVector2(box), 0f, mask);
                    break;
                case "capsule":
                    if (!(size is JObject capsule)) return UcliToolResult.Fail("2D capsule overlap 'size' requires {width, height, direction}.");
                    found = Physics2D.OverlapCapsuleAll(position, CapsuleSize2D(capsule), CapsuleDirection(capsule), 0f, mask);
                    break;
                default:
                    return UcliToolResult.Fail($"Unknown 2D shape: '{shape}'. Valid: circle, box, capsule.");
            }

            var colliders = new JArray();
            foreach (var collider in found) colliders.Add(ColliderFields(collider));
            return OverlapResult(colliders, "2D");
        }

        private static UcliToolResult OverlapResult(JArray colliders, string dimension) =>
            UcliToolResult.Ok(new JObject { ["colliders"] = colliders }, $"Overlap query found {colliders.Count} collider(s) ({dimension}).");

        /// <summary>The two params of a query as vectors of the dimension's size; an error naming the missing or short one.</summary>
        private static bool Pair(JObject p, string firstKey, string secondKey, bool is2D, string query, out float[] first, out float[] second, out UcliToolResult failure)
        {
            failure = null;
            var count = is2D ? 2 : 3;
            var axes = is2D ? "[x, y]" : "[x, y, z]";
            var label = is2D ? "2D" : "3D";
            second = null;
            if (!PhysicsParams.TryVector(p, firstKey, count, $"'{firstKey}' parameter is required (array of floats).", $"{label} {query} '{firstKey}' requires {axes}.", out first, out var error)
                || !PhysicsParams.TryVector(p, secondKey, count, $"'{secondKey}' parameter is required (array of floats).", $"{label} {query} '{secondKey}' requires {axes}.", out second, out error))
            {
                failure = UcliToolResult.Fail(error);
                return false;
            }
            return true;
        }

        private static bool TriggerInteraction(JObject p, out QueryTriggerInteraction interaction, out UcliToolResult failure)
        {
            interaction = QueryTriggerInteraction.UseGlobal;
            failure = null;
            var text = ParamReader.TextOf(p, "query_trigger_interaction");
            if (string.IsNullOrEmpty(text) || Enum.TryParse(text, true, out interaction)) return true;
            failure = UcliToolResult.Fail($"Invalid query_trigger_interaction: '{text}'. Valid: UseGlobal, Ignore, Collide.");
            return false;
        }

        /// <summary>The two cap centres of a capsule of <paramref name="height"/> and <paramref name="radius"/> along axis 0 (x), 1 (y) or 2 (z).</summary>
        private static void CapsuleEnds(Vector3 center, float radius, float height, int axis, out Vector3 point1, out Vector3 point2)
        {
            var half = Mathf.Max(0, height / 2f - radius);
            var along = axis == 0 ? Vector3.right : axis == 2 ? Vector3.forward : Vector3.up;
            point1 = center - along * half;
            point2 = center + along * half;
        }

        private static Vector2 CapsuleSize2D(JObject capsule) => new Vector2(capsule["width"]?.Value<float>() ?? 1f, capsule["height"]?.Value<float>() ?? 2f);

        private static CapsuleDirection2D CapsuleDirection(JObject capsule) =>
            string.Equals(capsule["direction"]?.ToString(), "horizontal", StringComparison.OrdinalIgnoreCase) ? CapsuleDirection2D.Horizontal : CapsuleDirection2D.Vertical;

        private static UcliToolResult Result3D(bool hit, RaycastHit info, string label)
        {
            if (!hit) return Miss($"{label} did not hit anything.");
            return UcliToolResult.Ok(HitFields(new JObject { ["hit"] = true }, info.point, info.normal, info.distance, info.collider), $"{label} hit '{info.collider.gameObject.name}'.");
        }

        private static UcliToolResult Result2D(RaycastHit2D hit, string label)
        {
            if (hit.collider == null) return Miss($"{label} did not hit anything.");
            return UcliToolResult.Ok(HitFields(new JObject { ["hit"] = true }, hit.point, hit.normal, hit.distance, hit.collider), $"{label} hit '{hit.collider.gameObject.name}'.");
        }

        private static UcliToolResult Miss(string message) => UcliToolResult.Ok(new JObject { ["hit"] = false }, message);

        private static JObject HitFields(JObject into, Vector3 point, Vector3 normal, float distance, Collider collider)
        {
            into["point"] = PhysicsParams.Vec(point);
            into["normal"] = PhysicsParams.Vec(normal);
            into["distance"] = distance;
            foreach (var property in ColliderFields(collider).Properties()) into[property.Name] = property.Value;
            return into;
        }

        private static JObject HitFields(JObject into, Vector2 point, Vector2 normal, float distance, Collider2D collider)
        {
            into["point"] = PhysicsParams.Vec(point);
            into["normal"] = PhysicsParams.Vec(normal);
            into["distance"] = distance;
            foreach (var property in ColliderFields(collider).Properties()) into[property.Name] = property.Value;
            return into;
        }

        private static JObject ColliderFields(Component collider) => new JObject
        {
            ["gameObject"] = collider.gameObject.name,
            ["instanceID"] = ObjectIds.Of(collider.gameObject),
            ["collider_type"] = collider.GetType().Name,
        };
    }
}
