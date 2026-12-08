using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `phys get-rigidbody|configure-rigidbody|apply-force` on a Rigidbody (3D) or Rigidbody2D. The dimension is the one
    /// the target has (3D when it has both) unless `dimension` says otherwise. A configure records Undo; a force changes
    /// the body's velocity at the next physics step.
    /// </summary>
    internal static class RigidbodyOps
    {
        private static readonly string[] Keys3D =
        {
            "mass", "drag", "lineardamping", "angulardrag", "angulardamping", "usegravity", "iskinematic", "interpolation",
            "collisiondetectionmode", "constraints",
        };

        private static readonly string[] Keys2D =
        {
            "mass", "gravityscale", "drag", "lineardamping", "angulardrag", "angulardamping", "bodytype", "simulated",
            "collisiondetectionmode", "constraints",
        };

        /// <summary>`target`, `search_method`, `dimension` -> the body's mass, damping, position, velocity and flags.</summary>
        public static UcliToolResult Get(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            if (string.IsNullOrEmpty(target)) return UcliToolResult.Fail("'target' parameter is required.");
            var go = PhysicsParams.FindTarget(p);
            if (go == null) return UcliToolResult.Fail($"GameObject not found: '{target}'.");
            var has3D = go.GetComponent<Rigidbody>() != null;
            var has2D = go.GetComponent<Rigidbody2D>() != null;
            if (!has3D && !has2D) return UcliToolResult.Fail($"No Rigidbody or Rigidbody2D found on '{go.name}'.");
            return Is2D(p, has2D, has3D) ? Get2D(go) : Get3D(go);
        }

        /// <summary>`target`, `search_method`, `dimension`, `properties` ({name: value}) -> the body's fields set. Every name is checked before any is applied.</summary>
        public static UcliToolResult Configure(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            if (string.IsNullOrEmpty(target)) return UcliToolResult.Fail("'target' parameter is required.");
            var properties = ParamReader.Structured(p, "properties") as JObject;
            if (properties == null || properties.Count == 0) return UcliToolResult.Fail("'properties' parameter is required and must be a non-empty object.");
            var go = PhysicsParams.FindTarget(p);
            if (go == null) return UcliToolResult.Fail($"GameObject not found: '{target}'.");
            var is2D = Is2D(p, go.GetComponent<Rigidbody2D>() != null, go.GetComponent<Rigidbody>() != null);
            return is2D ? Configure2D(go, properties) : Configure3D(go, properties);
        }

        /// <summary>`target`, `force_type` (normal|explosion), `force`, `torque`, `force_mode`, `position` and the explosion values -> a force applied.</summary>
        public static UcliToolResult ApplyForce(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            if (string.IsNullOrEmpty(target)) return UcliToolResult.Fail("'target' parameter is required.");
            var go = PhysicsParams.FindTarget(p);
            if (go == null) return UcliToolResult.Fail($"Target GameObject '{target}' not found.");

            var is2D = Is2D(p, go.GetComponent<Rigidbody2D>() != null, go.GetComponent<Rigidbody>() != null);
            if (is2D && go.GetComponent<Rigidbody2D>() == null) return UcliToolResult.Fail($"Target '{go.name}' has no Rigidbody2D. Add one before applying force.");
            if (!is2D && go.GetComponent<Rigidbody>() == null) return UcliToolResult.Fail($"Target '{go.name}' has no Rigidbody. Add one before applying force.");
            var kinematic = is2D ? go.GetComponent<Rigidbody2D>().bodyType == RigidbodyType2D.Kinematic : go.GetComponent<Rigidbody>().isKinematic;
            if (kinematic) return UcliToolResult.Fail($"Cannot apply force to kinematic Rigidbody on '{go.name}'.");

            var forceType = (ParamReader.TextOf(p, "force_type") ?? "normal").ToLowerInvariant();
            if (forceType == "explosion") return Explosion(p, go, is2D);
            if (forceType == "normal") return Normal(p, go, is2D);
            return UcliToolResult.Fail($"Unknown force_type: '{forceType}'. Valid types: normal, explosion.");
        }

        /// <summary>True for the 2D body: when asked for, else when the target has only a Rigidbody2D.</summary>
        private static bool Is2D(JObject p, bool has2D, bool has3D)
        {
            var requested = ParamReader.TextOf(p, "dimension")?.ToLowerInvariant();
            if (requested == PhysicsParams.Dim2D) return true;
            if (requested == PhysicsParams.Dim3D) return false;
            return has2D && !has3D;
        }

        private static UcliToolResult Get3D(GameObject go)
        {
            var body = go.GetComponent<Rigidbody>();
            if (body == null) return UcliToolResult.Fail($"No Rigidbody found on '{go.name}'.");
            var data = new JObject
            {
                ["target"] = go.name,
                ["instanceID"] = ObjectIds.Of(go),
                ["dimension"] = PhysicsParams.Dim3D,
                ["mass"] = body.mass,
#if UNITY_6000_0_OR_NEWER
                ["linearDamping"] = body.linearDamping,
                ["angularDamping"] = body.angularDamping,
#else
                ["linearDamping"] = body.drag,
                ["angularDamping"] = body.angularDrag,
#endif
                ["useGravity"] = body.useGravity,
                ["isKinematic"] = body.isKinematic,
                ["position"] = PhysicsParams.Vec(body.position),
                ["rotation"] = PhysicsParams.Vec(body.rotation),
#if UNITY_6000_0_OR_NEWER
                ["velocity"] = PhysicsParams.Vec(body.linearVelocity),
#else
                ["velocity"] = PhysicsParams.Vec(body.velocity),
#endif
                ["angularVelocity"] = PhysicsParams.Vec(body.angularVelocity),
                ["interpolation"] = body.interpolation.ToString(),
                ["collisionDetectionMode"] = body.collisionDetectionMode.ToString(),
                ["constraints"] = body.constraints.ToString(),
                ["isSleeping"] = body.IsSleeping(),
                ["centerOfMass"] = PhysicsParams.Vec(body.centerOfMass),
                ["maxAngularVelocity"] = body.maxAngularVelocity,
            };
#if UNITY_6000_0_OR_NEWER
            data["maxLinearVelocity"] = body.maxLinearVelocity;
#endif
            return UcliToolResult.Ok(data, $"Retrieved Rigidbody state for '{go.name}'.");
        }

        private static UcliToolResult Get2D(GameObject go)
        {
            var body = go.GetComponent<Rigidbody2D>();
            if (body == null) return UcliToolResult.Fail($"No Rigidbody2D found on '{go.name}'.");
            var data = new JObject
            {
                ["target"] = go.name,
                ["instanceID"] = ObjectIds.Of(go),
                ["dimension"] = PhysicsParams.Dim2D,
                ["mass"] = body.mass,
                ["gravityScale"] = body.gravityScale,
#if UNITY_6000_0_OR_NEWER
                ["linearDamping"] = body.linearDamping,
                ["angularDamping"] = body.angularDamping,
#else
                ["linearDamping"] = body.drag,
                ["angularDamping"] = body.angularDrag,
#endif
                ["bodyType"] = body.bodyType.ToString(),
                ["simulated"] = body.simulated,
                ["position"] = PhysicsParams.Vec(body.position),
                ["rotation"] = body.rotation,
#if UNITY_6000_0_OR_NEWER
                ["velocity"] = PhysicsParams.Vec(body.linearVelocity),
#else
                ["velocity"] = PhysicsParams.Vec(body.velocity),
#endif
                ["angularVelocity"] = body.angularVelocity,
                ["collisionDetectionMode"] = body.collisionDetectionMode.ToString(),
                ["constraints"] = body.constraints.ToString(),
                ["isSleeping"] = body.IsSleeping(),
                ["isAwake"] = body.IsAwake(),
                ["centerOfMass"] = PhysicsParams.Vec(body.centerOfMass),
            };
            return UcliToolResult.Ok(data, $"Retrieved Rigidbody2D state for '{go.name}'.");
        }

        private static UcliToolResult Configure3D(GameObject go, JObject properties)
        {
            var body = go.GetComponent<Rigidbody>();
            if (body == null) return UcliToolResult.Fail($"No Rigidbody found on '{go.name}'.");
            var unknown = Unknown(properties, Keys3D);
            if (unknown.Length > 0) return UcliToolResult.Fail($"Unknown Rigidbody property(ies): {string.Join(", ", unknown)}.");

            Undo.RecordObject(body, "Configure Rigidbody");
            var changed = new JArray();
            foreach (var property in properties.Properties())
            {
                var value = property.Value;
                switch (Normalize(property.Name))
                {
                    case "mass":
                        body.mass = value.Value<float>();
                        changed.Add("mass");
                        break;
                    case "drag":
                    case "lineardamping":
#if UNITY_6000_0_OR_NEWER
                        body.linearDamping = value.Value<float>();
#else
                        body.drag = value.Value<float>();
#endif
                        changed.Add("linearDamping");
                        break;
                    case "angulardrag":
                    case "angulardamping":
#if UNITY_6000_0_OR_NEWER
                        body.angularDamping = value.Value<float>();
#else
                        body.angularDrag = value.Value<float>();
#endif
                        changed.Add("angularDamping");
                        break;
                    case "usegravity":
                        body.useGravity = value.Value<bool>();
                        changed.Add("useGravity");
                        break;
                    case "iskinematic":
                        body.isKinematic = value.Value<bool>();
                        changed.Add("isKinematic");
                        break;
                    case "interpolation":
                        if (!Enum.TryParse<RigidbodyInterpolation>(value.ToString(), true, out var interpolation))
                        {
                            return UcliToolResult.Fail($"Invalid interpolation value: '{value}'. Valid: None, Interpolate, Extrapolate.");
                        }
                        body.interpolation = interpolation;
                        changed.Add("interpolation");
                        break;
                    case "collisiondetectionmode":
                        if (!Enum.TryParse<CollisionDetectionMode>(value.ToString(), true, out var detection))
                        {
                            return UcliToolResult.Fail($"Invalid collisionDetectionMode: '{value}'. Valid: Discrete, Continuous, ContinuousDynamic, ContinuousSpeculative.");
                        }
                        body.collisionDetectionMode = detection;
                        changed.Add("collisionDetectionMode");
                        break;
                    case "constraints":
                        if (value.Type == JTokenType.Integer)
                        {
                            body.constraints = (RigidbodyConstraints)value.Value<int>();
                        }
                        else if (Enum.TryParse<RigidbodyConstraints>(value.ToString(), true, out var constraints))
                        {
                            body.constraints = constraints;
                        }
                        else
                        {
                            return UcliToolResult.Fail($"Invalid constraints value: '{value}'. Use enum name (e.g. 'FreezePositionX, FreezeRotationY') or int flags.");
                        }
                        changed.Add("constraints");
                        break;
                }
            }
            EditorUtility.SetDirty(body);
            return UcliToolResult.Ok(
                new JObject { ["target"] = go.name, ["dimension"] = PhysicsParams.Dim3D, ["changed"] = changed },
                $"Configured Rigidbody on '{go.name}': {string.Join(", ", changed.Select(item => (string)item))}.");
        }

        private static UcliToolResult Configure2D(GameObject go, JObject properties)
        {
            var body = go.GetComponent<Rigidbody2D>();
            if (body == null) return UcliToolResult.Fail($"No Rigidbody2D found on '{go.name}'.");
            var unknown = Unknown(properties, Keys2D);
            if (unknown.Length > 0) return UcliToolResult.Fail($"Unknown Rigidbody2D property(ies): {string.Join(", ", unknown)}.");

            Undo.RecordObject(body, "Configure Rigidbody2D");
            var changed = new JArray();
            foreach (var property in properties.Properties())
            {
                var value = property.Value;
                switch (Normalize(property.Name))
                {
                    case "mass":
                        body.mass = value.Value<float>();
                        changed.Add("mass");
                        break;
                    case "gravityscale":
                        body.gravityScale = value.Value<float>();
                        changed.Add("gravityScale");
                        break;
                    case "drag":
                    case "lineardamping":
#if UNITY_6000_0_OR_NEWER
                        body.linearDamping = value.Value<float>();
#else
                        body.drag = value.Value<float>();
#endif
                        changed.Add("linearDamping");
                        break;
                    case "angulardrag":
                    case "angulardamping":
#if UNITY_6000_0_OR_NEWER
                        body.angularDamping = value.Value<float>();
#else
                        body.angularDrag = value.Value<float>();
#endif
                        changed.Add("angularDamping");
                        break;
                    case "bodytype":
                        if (!Enum.TryParse<RigidbodyType2D>(value.ToString(), true, out var bodyType))
                        {
                            return UcliToolResult.Fail($"Invalid bodyType: '{value}'. Valid: Dynamic, Kinematic, Static.");
                        }
                        body.bodyType = bodyType;
                        changed.Add("bodyType");
                        break;
                    case "simulated":
                        body.simulated = value.Value<bool>();
                        changed.Add("simulated");
                        break;
                    case "collisiondetectionmode":
                        if (!Enum.TryParse<CollisionDetectionMode2D>(value.ToString(), true, out var detection))
                        {
                            return UcliToolResult.Fail($"Invalid collisionDetectionMode: '{value}'. Valid: Discrete, Continuous.");
                        }
                        body.collisionDetectionMode = detection;
                        changed.Add("collisionDetectionMode");
                        break;
                    case "constraints":
                        if (value.Type == JTokenType.Integer)
                        {
                            body.constraints = (RigidbodyConstraints2D)value.Value<int>();
                        }
                        else if (Enum.TryParse<RigidbodyConstraints2D>(value.ToString(), true, out var constraints))
                        {
                            body.constraints = constraints;
                        }
                        else
                        {
                            return UcliToolResult.Fail($"Invalid constraints value: '{value}'. Use enum name (e.g. 'FreezePositionX, FreezeRotation') or int flags.");
                        }
                        changed.Add("constraints");
                        break;
                }
            }
            EditorUtility.SetDirty(body);
            return UcliToolResult.Ok(
                new JObject { ["target"] = go.name, ["dimension"] = PhysicsParams.Dim2D, ["changed"] = changed },
                $"Configured Rigidbody2D on '{go.name}': {string.Join(", ", changed.Select(item => (string)item))}.");
        }

        private static UcliToolResult Normal(JObject p, GameObject go, bool is2D)
        {
            var force = ParamReader.Structured(p, "force") as JArray;
            var torque = ParamReader.Structured(p, "torque");
            if (force == null && torque == null) return UcliToolResult.Fail("Either 'force' or 'torque' (or both) must be provided.");
            var modeText = ParamReader.TextOf(p, "force_mode");
            var position = PhysicsParams.Components(p, "position");

            var data = new JObject { ["target"] = go.name, ["dimension"] = is2D ? PhysicsParams.Dim2D : PhysicsParams.Dim3D, ["force_type"] = "normal" };
            var applied = new System.Collections.Generic.List<string>();
            if (is2D)
            {
                var mode = ForceMode2D.Force;
                if (!string.IsNullOrEmpty(modeText))
                {
                    if (!Enum.TryParse(modeText, true, out mode)) return UcliToolResult.Fail($"Invalid ForceMode2D: '{modeText}'. Valid values: Force, Impulse.");
                    if (mode != ForceMode2D.Force && mode != ForceMode2D.Impulse) return UcliToolResult.Fail($"ForceMode2D only supports Force and Impulse, not '{modeText}'.");
                }
                data["force_mode"] = mode.ToString();
                var body = go.GetComponent<Rigidbody2D>();
                if (force != null)
                {
                    var vector = PhysicsParams.Components(force);
                    if (vector == null || vector.Length < 2) return UcliToolResult.Fail("'force' array must contain at least 2 floats for 2D.");
                    if (position != null)
                    {
                        if (position.Length < 2) return UcliToolResult.Fail("'position' array must contain at least 2 floats for 2D.");
                        body.AddForceAtPosition(PhysicsParams.ToVector2(vector), PhysicsParams.ToVector2(position), mode);
                    }
                    else
                    {
                        body.AddForce(PhysicsParams.ToVector2(vector), mode);
                    }
                    data["force"] = PhysicsParams.Vec(vector[0], vector[1]);
                    applied.Add("force");
                }
                if (torque != null)
                {
                    if (!PhysicsParams.TryFloat(torque, out var amount)) return UcliToolResult.Fail("'torque' must be a number for 2D.");
                    body.AddTorque(amount, mode);
                    data["torque"] = amount;
                    applied.Add("torque");
                }
            }
            else
            {
                var mode = ForceMode.Force;
                if (!string.IsNullOrEmpty(modeText) && !Enum.TryParse(modeText, true, out mode))
                {
                    return UcliToolResult.Fail($"Invalid ForceMode: '{modeText}'. Valid values: Force, Impulse, Acceleration, VelocityChange.");
                }
                data["force_mode"] = mode.ToString();
                var body = go.GetComponent<Rigidbody>();
                if (force != null)
                {
                    var vector = PhysicsParams.Components(force);
                    if (vector == null || vector.Length < 3) return UcliToolResult.Fail("'force' array must contain at least 3 floats for 3D.");
                    if (position != null)
                    {
                        if (position.Length < 3) return UcliToolResult.Fail("'position' array must contain at least 3 floats for 3D.");
                        body.AddForceAtPosition(PhysicsParams.ToVector3(vector), PhysicsParams.ToVector3(position), mode);
                    }
                    else
                    {
                        body.AddForce(PhysicsParams.ToVector3(vector), mode);
                    }
                    data["force"] = PhysicsParams.Vec(vector[0], vector[1], vector[2]);
                    applied.Add("force");
                }
                if (torque != null)
                {
                    var vector = PhysicsParams.Components(torque);
                    if (vector == null || vector.Length < 3) return UcliToolResult.Fail("'torque' array must contain at least 3 floats for 3D.");
                    body.AddTorque(PhysicsParams.ToVector3(vector), mode);
                    data["torque"] = PhysicsParams.Vec(vector[0], vector[1], vector[2]);
                    applied.Add("torque");
                }
            }
            return UcliToolResult.Ok(data, $"Applied {string.Join(" and ", applied)} to '{go.name}'.");
        }

        private static UcliToolResult Explosion(JObject p, GameObject go, bool is2D)
        {
            if (is2D) return UcliToolResult.Fail("Explosion force is only available for 3D physics.");
            var force = PhysicsParams.Float(p, "explosion_force");
            if (force == null) return UcliToolResult.Fail("'explosion_force' is required for explosion force type.");
            var center = PhysicsParams.Components(p, "explosion_position");
            if (center == null || center.Length < 3) return UcliToolResult.Fail("'explosion_position' array (3 floats) is required for explosion force type.");
            var radius = PhysicsParams.Float(p, "explosion_radius");
            if (radius == null) return UcliToolResult.Fail("'explosion_radius' is required for explosion force type.");
            var upwards = PhysicsParams.Float(p, "upwards_modifier") ?? 0f;

            var modeText = ParamReader.TextOf(p, "force_mode");
            var mode = ForceMode.Force;
            if (!string.IsNullOrEmpty(modeText) && !Enum.TryParse(modeText, true, out mode))
            {
                return UcliToolResult.Fail($"Invalid ForceMode: '{modeText}'. Valid values: Force, Impulse, Acceleration, VelocityChange.");
            }

            go.GetComponent<Rigidbody>().AddExplosionForce(force.Value, PhysicsParams.ToVector3(center), radius.Value, upwards, mode);
            return UcliToolResult.Ok(new JObject
            {
                ["target"] = go.name,
                ["dimension"] = PhysicsParams.Dim3D,
                ["force_type"] = "explosion",
                ["force_mode"] = mode.ToString(),
                ["explosion_position"] = PhysicsParams.Vec(center[0], center[1], center[2]),
                ["explosion_force"] = force.Value,
                ["explosion_radius"] = radius.Value,
                ["upwards_modifier"] = upwards,
            }, $"Applied explosion force to '{go.name}'.");
        }

        private static string Normalize(string name) => name.ToLowerInvariant().Replace("_", "");

        private static string[] Unknown(JObject properties, string[] valid) =>
            properties.Properties().Select(property => property.Name).Where(name => Array.IndexOf(valid, Normalize(name)) < 0).ToArray();
    }
}
