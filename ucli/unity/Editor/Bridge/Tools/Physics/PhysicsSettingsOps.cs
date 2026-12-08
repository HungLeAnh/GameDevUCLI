using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `phys get-settings|set-settings|get-collision-matrix|set-collision-matrix`, 3D by default and 2D with
    /// `dimension=2d`. A change goes into the live physics settings and marks the settings asset dirty; nothing saves it.
    /// </summary>
    internal static class PhysicsSettingsOps
    {
        private const int LayerCount = 32;

        private static readonly string[] Settings3D =
        {
            "gravity", "defaultContactOffset", "sleepThreshold", "defaultSolverIterations", "defaultSolverVelocityIterations",
            "bounceThreshold", "defaultMaxAngularSpeed", "queriesHitTriggers", "queriesHitBackfaces", "simulationMode", "autoSyncTransforms",
        };

        private static readonly string[] Settings2D =
        {
            "gravity", "velocityIterations", "positionIterations", "queriesHitTriggers", "queriesStartInColliders",
            "callbacksOnDisable", "autoSyncTransforms",
        };

        /// <summary>`dimension` -> the physics settings of that dimension.</summary>
        public static UcliToolResult GetSettings(JObject p)
        {
            var dimension = PhysicsParams.Dimension(p);
            if (dimension == PhysicsParams.Dim2D) return UcliToolResult.Ok(Settings2DData(), "Physics2D settings retrieved.");
            if (dimension != PhysicsParams.Dim3D) return UcliToolResult.Fail(PhysicsParams.InvalidDimension(dimension));
            return UcliToolResult.Ok(Settings3DData(), "Physics3D settings retrieved.");
        }

        /// <summary>`dimension`, `settings` ({name: value}) -> the names that changed. Every name is checked before any is applied.</summary>
        public static UcliToolResult SetSettings(JObject p)
        {
            var dimension = PhysicsParams.Dimension(p);
            var settings = ParamReader.Structured(p, "settings") as JObject;
            if (settings == null || settings.Count == 0) return UcliToolResult.Fail("'settings' parameter is required and must be a non-empty object.");
            if (dimension != PhysicsParams.Dim3D && dimension != PhysicsParams.Dim2D) return UcliToolResult.Fail(PhysicsParams.InvalidDimension(dimension));

            var is2D = dimension == PhysicsParams.Dim2D;
            var valid = is2D ? Settings2D : Settings3D;
            var unknown = settings.Properties().Select(property => property.Name)
                .Where(name => !valid.Any(known => string.Equals(known, name, StringComparison.OrdinalIgnoreCase))).ToList();
            if (unknown.Count > 0) return UcliToolResult.Fail($"Unknown {(is2D ? "2D" : "3D")} physics setting(s): {string.Join(", ", unknown)}.");

            var writes = new List<KeyValuePair<string, Func<bool>>>();
            var failure = is2D ? Plan2D(settings, writes) : Plan3D(settings, writes);
            if (failure != null) return UcliToolResult.Fail(failure);
            var changed = new JArray();
            foreach (var write in writes)
            {
                if (write.Value()) changed.Add(write.Key);
            }
            MarkDirty(is2D ? "ProjectSettings/Physics2DSettings.asset" : "ProjectSettings/DynamicsManager.asset");
            return UcliToolResult.Ok(new JObject { ["changed"] = changed }, $"Updated {changed.Count} physics {(is2D ? "2D" : "3D")} setting(s).");
        }

        /// <summary>`dimension` -> the named layers and, per layer, which lower-or-equal layers it collides with.</summary>
        public static UcliToolResult GetCollisionMatrix(JObject p)
        {
            var dimension = PhysicsParams.Dimension(p);
            if (dimension != PhysicsParams.Dim3D && dimension != PhysicsParams.Dim2D) return UcliToolResult.Fail(PhysicsParams.InvalidDimension(dimension));

            var layers = new JArray();
            var populated = new List<int>();
            for (var i = 0; i < LayerCount; i++)
            {
                var name = LayerMask.LayerToName(i);
                if (string.IsNullOrEmpty(name)) continue;
                layers.Add(new JObject { ["index"] = i, ["name"] = name });
                populated.Add(i);
            }

            var matrix = new JObject();
            foreach (var i in populated)
            {
                var row = new JObject();
                foreach (var j in populated.Where(j => j <= i)) row[LayerMask.LayerToName(j)] = !Ignored(dimension, i, j);
                matrix[LayerMask.LayerToName(i)] = row;
            }
            return UcliToolResult.Ok(new JObject { ["layers"] = layers, ["matrix"] = matrix }, $"Collision matrix retrieved ({dimension}).");
        }

        /// <summary>`dimension`, `layer_a`, `layer_b` (names or indexes), `collide` (default true) -> that layer pair switched.</summary>
        public static UcliToolResult SetCollisionMatrix(JObject p)
        {
            var dimension = PhysicsParams.Dimension(p);
            if (dimension != PhysicsParams.Dim3D && dimension != PhysicsParams.Dim2D) return UcliToolResult.Fail(PhysicsParams.InvalidDimension(dimension));
            var tokenA = ParamReader.Token(p, "layer_a");
            var tokenB = ParamReader.Token(p, "layer_b");
            if (tokenA == null) return UcliToolResult.Fail("'layer_a' parameter is required.");
            if (tokenB == null) return UcliToolResult.Fail("'layer_b' parameter is required.");
            var layerA = ResolveLayer(tokenA);
            var layerB = ResolveLayer(tokenB);
            if (layerA < 0 || layerA >= LayerCount) return UcliToolResult.Fail($"Invalid layer_a: '{tokenA}'. Layer not found or out of range.");
            if (layerB < 0 || layerB >= LayerCount) return UcliToolResult.Fail($"Invalid layer_b: '{tokenB}'. Layer not found or out of range.");

            var collide = ParamReader.FlagOf(p, "collide") ?? true;
            if (dimension == PhysicsParams.Dim2D)
            {
                Physics2D.IgnoreLayerCollision(layerA, layerB, !collide);
                MarkDirty("ProjectSettings/Physics2DSettings.asset");
            }
            else
            {
                Physics.IgnoreLayerCollision(layerA, layerB, !collide);
                MarkDirty("ProjectSettings/DynamicsManager.asset");
            }

            var nameA = NameOrNumber(layerA);
            var nameB = NameOrNumber(layerB);
            return UcliToolResult.Ok(
                new JObject { ["layer_a"] = nameA, ["layer_b"] = nameB, ["collide"] = collide, ["dimension"] = dimension },
                $"Collision between '{nameA}' and '{nameB}' set to {(collide ? "enabled" : "disabled")} ({dimension}).");
        }

        private static JObject Settings3DData()
        {
            var autoSync = PhysicsCompat.ReadBool(PhysicsCompat.Physics3D, "autoSyncTransforms");
            return new JObject
            {
                ["dimension"] = PhysicsParams.Dim3D,
                ["gravity"] = PhysicsParams.Vec(Physics.gravity),
                ["defaultContactOffset"] = Physics.defaultContactOffset,
                ["sleepThreshold"] = Physics.sleepThreshold,
                ["defaultSolverIterations"] = Physics.defaultSolverIterations,
                ["defaultSolverVelocityIterations"] = Physics.defaultSolverVelocityIterations,
                ["bounceThreshold"] = Physics.bounceThreshold,
                ["defaultMaxAngularSpeed"] = Physics.defaultMaxAngularSpeed,
                ["queriesHitTriggers"] = Physics.queriesHitTriggers,
                ["queriesHitBackfaces"] = Physics.queriesHitBackfaces,
                ["simulationMode"] = Physics.simulationMode.ToString(),
                ["autoSyncTransforms"] = autoSync.HasValue ? new JValue(autoSync.Value) : JValue.CreateNull(),
            };
        }

        private static JObject Settings2DData()
        {
            var iterations = PhysicsCompat.Physics2DType;
            var velocity = PhysicsCompat.ReadInt(iterations, "velocityIterations");
            var position = PhysicsCompat.ReadInt(iterations, "positionIterations");
            var callbacks = PhysicsCompat.ReadBool(iterations, "callbacksOnDisable");
            var autoSync = PhysicsCompat.ReadBool(iterations, "autoSyncTransforms");
            return new JObject
            {
                ["dimension"] = PhysicsParams.Dim2D,
                ["gravity"] = PhysicsParams.Vec(Physics2D.gravity),
                ["velocityIterations"] = velocity.HasValue ? new JValue(velocity.Value) : JValue.CreateNull(),
                ["positionIterations"] = position.HasValue ? new JValue(position.Value) : JValue.CreateNull(),
                ["queriesHitTriggers"] = Physics2D.queriesHitTriggers,
                ["queriesStartInColliders"] = Physics2D.queriesStartInColliders,
                ["callbacksOnDisable"] = callbacks.HasValue ? new JValue(callbacks.Value) : JValue.CreateNull(),
                ["autoSyncTransforms"] = autoSync.HasValue ? new JValue(autoSync.Value) : JValue.CreateNull(),
            };
        }

        /// <summary>
        /// Reads every 3D value into a pending write; an error for the first value of the wrong type, before anything is
        /// written. A write answers whether it took (a setting this Unity lacks does not).
        /// </summary>
        private static string Plan3D(JObject settings, List<KeyValuePair<string, Func<bool>>> writes)
        {
            foreach (var property in settings.Properties())
            {
                var value = property.Value;
                string error = null;
                switch (property.Name.ToLowerInvariant())
                {
                    case "gravity":
                        var gravity = PhysicsParams.Components(value);
                        if (gravity == null || gravity.Length < 3) return "3D gravity requires [x, y, z] array.";
                        writes.Add(Write("gravity", () => Physics.gravity = PhysicsParams.ToVector3(gravity)));
                        break;
                    case "defaultcontactoffset":
                        if (Number(property, out var offset, ref error)) writes.Add(Write("defaultContactOffset", () => Physics.defaultContactOffset = offset));
                        break;
                    case "sleepthreshold":
                        if (Number(property, out var sleep, ref error)) writes.Add(Write("sleepThreshold", () => Physics.sleepThreshold = sleep));
                        break;
                    case "defaultsolveriterations":
                        if (Whole(property, out var solver, ref error)) writes.Add(Write("defaultSolverIterations", () => Physics.defaultSolverIterations = solver));
                        break;
                    case "defaultsolvervelocityiterations":
                        if (Whole(property, out var velocity, ref error))
                        {
                            writes.Add(Write("defaultSolverVelocityIterations", () => Physics.defaultSolverVelocityIterations = velocity));
                        }
                        break;
                    case "bouncethreshold":
                        if (Number(property, out var bounce, ref error)) writes.Add(Write("bounceThreshold", () => Physics.bounceThreshold = bounce));
                        break;
                    case "defaultmaxangularspeed":
                        if (Number(property, out var angular, ref error)) writes.Add(Write("defaultMaxAngularSpeed", () => Physics.defaultMaxAngularSpeed = angular));
                        break;
                    case "querieshittriggers":
                        if (Flag(property, out var triggers, ref error)) writes.Add(Write("queriesHitTriggers", () => Physics.queriesHitTriggers = triggers));
                        break;
                    case "querieshitbackfaces":
                        if (Flag(property, out var backfaces, ref error)) writes.Add(Write("queriesHitBackfaces", () => Physics.queriesHitBackfaces = backfaces));
                        break;
                    case "simulationmode":
                        if (!Enum.TryParse<SimulationMode>(value.ToString(), true, out var mode))
                        {
                            return $"Invalid simulationMode: '{value}'. Valid: FixedUpdate, Update, Script.";
                        }
                        writes.Add(Write("simulationMode", () => Physics.simulationMode = mode));
                        break;
                    case "autosynctransforms":
                        if (Flag(property, out var sync3D, ref error))
                        {
                            writes.Add(new KeyValuePair<string, Func<bool>>("autoSyncTransforms",
                                () => PhysicsCompat.TryWrite(PhysicsCompat.Physics3D, "autoSyncTransforms", sync3D)));
                        }
                        break;
                }
                if (error != null) return error;
            }
            return null;
        }

        /// <summary>Like <see cref="Plan3D"/> for the 2D settings.</summary>
        private static string Plan2D(JObject settings, List<KeyValuePair<string, Func<bool>>> writes)
        {
            var type = PhysicsCompat.Physics2DType;
            foreach (var property in settings.Properties())
            {
                var value = property.Value;
                string error = null;
                switch (property.Name.ToLowerInvariant())
                {
                    case "gravity":
                        var gravity = PhysicsParams.Components(value);
                        if (gravity == null || gravity.Length < 2) return "2D gravity requires [x, y] array.";
                        writes.Add(Write("gravity", () => Physics2D.gravity = PhysicsParams.ToVector2(gravity)));
                        break;
                    case "velocityiterations":
                        if (Whole(property, out var velocity, ref error))
                        {
                            writes.Add(new KeyValuePair<string, Func<bool>>("velocityIterations", () => PhysicsCompat.TryWrite(type, "velocityIterations", velocity)));
                        }
                        break;
                    case "positioniterations":
                        if (Whole(property, out var position, ref error))
                        {
                            writes.Add(new KeyValuePair<string, Func<bool>>("positionIterations", () => PhysicsCompat.TryWrite(type, "positionIterations", position)));
                        }
                        break;
                    case "querieshittriggers":
                        if (Flag(property, out var triggers, ref error)) writes.Add(Write("queriesHitTriggers", () => Physics2D.queriesHitTriggers = triggers));
                        break;
                    case "queriesstartincolliders":
                        if (Flag(property, out var start, ref error)) writes.Add(Write("queriesStartInColliders", () => Physics2D.queriesStartInColliders = start));
                        break;
                    case "callbacksondisable":
                        if (Flag(property, out var callbacks, ref error))
                        {
                            writes.Add(new KeyValuePair<string, Func<bool>>("callbacksOnDisable", () => PhysicsCompat.TryWrite(type, "callbacksOnDisable", callbacks)));
                        }
                        break;
                    case "autosynctransforms":
                        if (Flag(property, out var sync2D, ref error))
                        {
                            writes.Add(new KeyValuePair<string, Func<bool>>("autoSyncTransforms", () => PhysicsCompat.TryWrite(type, "autoSyncTransforms", sync2D)));
                        }
                        break;
                }
                if (error != null) return error;
            }
            return null;
        }

        private static KeyValuePair<string, Func<bool>> Write(string name, Action apply) =>
            new KeyValuePair<string, Func<bool>>(name, () =>
            {
                apply();
                return true;
            });

        private static bool Number(JProperty property, out float value, ref string error)
        {
            var number = ParamReader.FloatValue(property.Value);
            value = number ?? 0f;
            if (number == null) error = $"'{property.Name}' must be a number, got '{property.Value}'.";
            return number != null;
        }

        /// <summary>An int; a fraction rounds half to even, as the Newtonsoft conversion these reads used did.</summary>
        private static bool Whole(JProperty property, out int value, ref string error)
        {
            var number = ParamReader.IntValue(property.Value, IntFraction.RoundToEven);
            value = number ?? 0;
            if (number == null) error = $"'{property.Name}' must be an integer, got '{property.Value}'.";
            return number != null;
        }

        /// <summary>A bool, "true"/"false", or a JSON integer (non-zero is true), as the Newtonsoft conversion these reads used did.</summary>
        private static bool Flag(JProperty property, out bool value, ref string error)
        {
            var flag = ParamReader.BoolValue(property.Value)
                       ?? (property.Value.Type == JTokenType.Integer ? (long)property.Value != 0 : (bool?)null);
            value = flag ?? false;
            if (flag == null) error = $"'{property.Name}' must be true or false, got '{property.Value}'.";
            return flag != null;
        }

        private static bool Ignored(string dimension, int a, int b) =>
            dimension == PhysicsParams.Dim2D ? Physics2D.GetIgnoreLayerCollision(a, b) : Physics.GetIgnoreLayerCollision(a, b);

        private static int ResolveLayer(JToken token)
        {
            if (token.Type == JTokenType.Integer)
            {
                var index = token.Value<int>();
                return index >= 0 && index < LayerCount ? index : -1;
            }
            var name = token.ToString();
            if (int.TryParse(name, out var parsed)) return parsed >= 0 && parsed < LayerCount ? parsed : -1;
            return LayerMask.NameToLayer(name);
        }

        private static string NameOrNumber(int layer)
        {
            var name = LayerMask.LayerToName(layer);
            return string.IsNullOrEmpty(name) ? layer.ToString() : name;
        }

        private static void MarkDirty(string assetPath)
        {
            // A ProjectSettings/*.asset file holds one settings object: dirty it so the change is written.
            var settings = AssetDatabase.LoadAllAssetsAtPath(assetPath)?.FirstOrDefault();
            if (settings != null) EditorUtility.SetDirty(settings);
        }
    }
}
