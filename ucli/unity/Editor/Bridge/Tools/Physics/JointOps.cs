using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `phys add-joint|configure-joint|remove-joint`: 3D joints (fixed, hinge, spring, character, configurable) on a
    /// Rigidbody and 2D joints on a Rigidbody2D. Every change records Undo.
    /// </summary>
    internal static class JointOps
    {
        private static readonly KeyValuePair<string, Type>[] Joints3D =
        {
            new KeyValuePair<string, Type>("fixed", typeof(FixedJoint)),
            new KeyValuePair<string, Type>("hinge", typeof(HingeJoint)),
            new KeyValuePair<string, Type>("spring", typeof(SpringJoint)),
            new KeyValuePair<string, Type>("character", typeof(CharacterJoint)),
            new KeyValuePair<string, Type>("configurable", typeof(ConfigurableJoint)),
        };

        private static readonly KeyValuePair<string, Type>[] Joints2D =
        {
            new KeyValuePair<string, Type>("distance", typeof(DistanceJoint2D)),
            new KeyValuePair<string, Type>("fixed", typeof(FixedJoint2D)),
            new KeyValuePair<string, Type>("friction", typeof(FrictionJoint2D)),
            new KeyValuePair<string, Type>("hinge", typeof(HingeJoint2D)),
            new KeyValuePair<string, Type>("relative", typeof(RelativeJoint2D)),
            new KeyValuePair<string, Type>("slider", typeof(SliderJoint2D)),
            new KeyValuePair<string, Type>("spring", typeof(SpringJoint2D)),
            new KeyValuePair<string, Type>("target", typeof(TargetJoint2D)),
            new KeyValuePair<string, Type>("wheel", typeof(WheelJoint2D)),
        };

        /// <summary>`target`, `joint_type`, `connected_body`, `dimension`, `properties` -> a joint added to the target's Rigidbody.</summary>
        public static UcliToolResult Add(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            if (string.IsNullOrEmpty(target)) return UcliToolResult.Fail("'target' parameter is required.");
            var jointType = ParamReader.TextOf(p, "joint_type");
            if (string.IsNullOrEmpty(jointType)) return UcliToolResult.Fail("'joint_type' parameter is required.");
            var go = PhysicsParams.FindTarget(p);
            if (go == null) return UcliToolResult.Fail($"Target GameObject '{target}' not found.");

            var requested = ParamReader.TextOf(p, "dimension")?.ToLowerInvariant();
            var has3D = go.GetComponent<Rigidbody>() != null;
            var has2D = go.GetComponent<Rigidbody2D>() != null;
            bool is2D;
            if (requested == PhysicsParams.Dim2D)
            {
                if (!has2D) return UcliToolResult.Fail($"Target '{go.name}' has no Rigidbody2D.");
                is2D = true;
            }
            else if (requested == PhysicsParams.Dim3D)
            {
                if (!has3D) return UcliToolResult.Fail($"Target '{go.name}' has no Rigidbody.");
                is2D = false;
            }
            else if (!string.IsNullOrEmpty(requested))
            {
                return UcliToolResult.Fail(PhysicsParams.InvalidDimension(requested));
            }
            else
            {
                is2D = has2D && !has3D;
            }
            if (!is2D && !has3D) return UcliToolResult.Fail($"Target '{go.name}' has no Rigidbody or Rigidbody2D. Add one before adding a joint.");

            var table = is2D ? Joints2D : Joints3D;
            var type = TypeOf(table, jointType);
            if (type == null)
            {
                return UcliToolResult.Fail($"Unknown {(is2D ? "2D" : "3D")} joint type: '{jointType}'. Valid types: {string.Join(", ", table.Select(entry => entry.Key))}.");
            }

            var connectedName = ParamReader.TextOf(p, "connected_body");
            GameObject connected = null;
            if (!string.IsNullOrEmpty(connectedName))
            {
                connected = TargetResolver.FindTarget(connectedName, ParamReader.TextOf(p, "search_method"));
                if (connected == null) return UcliToolResult.Fail($"Connected body GameObject '{connectedName}' not found.");
                if (is2D && connected.GetComponent<Rigidbody2D>() == null) return UcliToolResult.Fail($"Connected body '{connected.name}' has no Rigidbody2D.");
                if (!is2D && connected.GetComponent<Rigidbody>() == null) return UcliToolResult.Fail($"Connected body '{connected.name}' has no Rigidbody.");
            }

            var joint = Undo.AddComponent(go, type);
            if (joint == null) return UcliToolResult.Fail($"Failed to add {type.Name} to '{go.name}'.");
            if (connected != null)
            {
                if (is2D) ((Joint2D)joint).connectedBody = connected.GetComponent<Rigidbody2D>();
                else ((Joint)joint).connectedBody = connected.GetComponent<Rigidbody>();
            }
            SetProperties(joint, ParamReader.Structured(p, "properties") as JObject);
            EditorUtility.SetDirty(go);

            return UcliToolResult.Ok(
                new JObject { ["jointType"] = type.Name, ["instanceID"] = ObjectIds.Of(joint), ["gameObjectInstanceID"] = ObjectIds.Of(go) },
                $"{type.Name} added to '{go.name}'.");
        }

        /// <summary>`target`, `joint_type`, `component_index`, and `motor`, `limits`, `spring`, `drive`, `properties` -> that joint configured.</summary>
        public static UcliToolResult Configure(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            if (string.IsNullOrEmpty(target)) return UcliToolResult.Fail("'target' parameter is required.");
            var go = PhysicsParams.FindTarget(p);
            if (go == null) return UcliToolResult.Fail($"Target GameObject '{target}' not found.");

            var jointType = ParamReader.TextOf(p, "joint_type");
            var index = ParamReader.IntOf(p, "component_index");
            if (index.HasValue && string.IsNullOrEmpty(jointType)) return UcliToolResult.Fail("component_index requires joint_type to be specified.");

            var joint = Resolve(go, jointType, index, out var foundCount);
            if (joint == null)
            {
                if (index.HasValue && foundCount >= 0) return UcliToolResult.Fail($"component_index {index.Value} out of range. Found {foundCount} joint(s) on '{go.name}'.");
                if (!string.IsNullOrEmpty(jointType)) return UcliToolResult.Fail($"No joint of type '{jointType}' found on '{go.name}'.");
                var total = go.GetComponents<Joint>().Length + go.GetComponents<Joint2D>().Length;
                return UcliToolResult.Fail(total > 1
                    ? $"Multiple joints found on '{go.name}' ({total} total). Specify 'joint_type' to target a specific joint."
                    : $"No joint found on '{go.name}'.");
            }

            Undo.RecordObject(joint, $"Configure {joint.GetType().Name}");
            var configured = new JArray();
            var failure = ApplyMotor(joint, ParamReader.Structured(p, "motor") as JObject, configured)
                          ?? ApplyLimits(joint, ParamReader.Structured(p, "limits") as JObject, configured)
                          ?? ApplySpring(joint, ParamReader.Structured(p, "spring") as JObject, configured)
                          ?? ApplyDrive(joint, ParamReader.Structured(p, "drive") as JObject, configured);
            if (failure != null) return failure;

            var properties = ParamReader.Structured(p, "properties") as JObject;
            if (properties != null)
            {
                SetProperties(joint, properties);
                configured.Add("properties");
            }
            EditorUtility.SetDirty(joint);

            return UcliToolResult.Ok(
                new JObject { ["jointType"] = joint.GetType().Name, ["configured"] = configured, ["instanceID"] = ObjectIds.Of(joint) },
                $"Configured {joint.GetType().Name} on '{go.name}': {string.Join(", ", configured.Select(item => (string)item))}.");
        }

        /// <summary>`target`, `joint_type`, `component_index` -> that joint (all of the type, or every joint) removed.</summary>
        public static UcliToolResult Remove(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            if (string.IsNullOrEmpty(target)) return UcliToolResult.Fail("'target' parameter is required.");
            var go = PhysicsParams.FindTarget(p);
            if (go == null) return UcliToolResult.Fail($"Target GameObject '{target}' not found.");

            var jointType = ParamReader.TextOf(p, "joint_type");
            var index = ParamReader.IntOf(p, "component_index");
            if (index.HasValue && string.IsNullOrEmpty(jointType)) return UcliToolResult.Fail("component_index requires joint_type to be specified.");

            var doomed = new List<Component>();
            if (!string.IsNullOrEmpty(jointType))
            {
                var is2D = go.GetComponent<Rigidbody2D>() != null;
                var table = is2D ? Joints2D : Joints3D;
                var type = TypeOf(table, jointType);
                if (type == null)
                {
                    return UcliToolResult.Fail($"Unknown {(is2D ? "2D" : "3D")} joint type: '{jointType}'. Valid types: {string.Join(", ", table.Select(entry => entry.Key))}.");
                }
                var components = go.GetComponents(type);
                if (index.HasValue)
                {
                    if (index.Value < 0 || index.Value >= components.Length)
                    {
                        return UcliToolResult.Fail($"component_index {index.Value} out of range. Found {components.Length} '{type.Name}' joint(s) on '{go.name}'.");
                    }
                    doomed.Add(components[index.Value]);
                }
                else
                {
                    doomed.AddRange(components);
                }
            }
            else
            {
                doomed.AddRange(go.GetComponents<Joint>());
                doomed.AddRange(go.GetComponents<Joint2D>());
            }

            if (doomed.Count == 0)
            {
                return UcliToolResult.Fail($"No joints{(string.IsNullOrEmpty(jointType) ? "" : $" of type '{jointType}'")} found on '{go.name}'.");
            }
            foreach (var joint in doomed) Undo.DestroyObjectImmediate(joint);
            EditorUtility.SetDirty(go);

            return UcliToolResult.Ok(
                new JObject { ["removedCount"] = doomed.Count, ["gameObjectInstanceID"] = ObjectIds.Of(go) },
                $"Removed {doomed.Count} joint(s) from '{go.name}'.");
        }

        private static Type TypeOf(KeyValuePair<string, Type>[] table, string name)
        {
            var key = name.ToLowerInvariant();
            foreach (var entry in table)
            {
                if (entry.Key == key) return entry.Value;
            }
            return null;
        }

        /// <summary>The joint of that type (nth when an index is given) or, with no type, the only joint; null when there is none or several.</summary>
        private static Component Resolve(GameObject go, string jointType, int? index, out int foundCount)
        {
            foundCount = -1;
            if (!string.IsNullOrEmpty(jointType))
            {
                var type = TypeOf(go.GetComponent<Rigidbody2D>() != null ? Joints2D : Joints3D, jointType);
                if (type == null) return null;
                if (!index.HasValue) return go.GetComponent(type);
                var components = go.GetComponents(type);
                foundCount = components.Length;
                return index.Value >= 0 && index.Value < components.Length ? components[index.Value] : null;
            }
            var joints3D = go.GetComponents<Joint>();
            var joints2D = go.GetComponents<Joint2D>();
            if (joints3D.Length + joints2D.Length != 1) return null;
            return joints3D.Length == 1 ? (Component)joints3D[0] : joints2D[0];
        }

        private static UcliToolResult ApplyMotor(Component joint, JObject motor, JArray configured)
        {
            if (motor == null) return null;
            if (!(joint is HingeJoint hinge)) return UcliToolResult.Fail($"Motor configuration is only supported on HingeJoint, not {joint.GetType().Name}.");
            var value = hinge.motor;
            if (motor["targetVelocity"] != null) value.targetVelocity = motor["targetVelocity"].Value<float>();
            if (motor["force"] != null) value.force = motor["force"].Value<float>();
            if (motor["freeSpin"] != null) value.freeSpin = motor["freeSpin"].Value<bool>();
            hinge.motor = value;
            hinge.useMotor = true;
            configured.Add("motor");
            return null;
        }

        private static UcliToolResult ApplyLimits(Component joint, JObject limits, JArray configured)
        {
            if (limits == null) return null;
            if (!(joint is HingeJoint hinge)) return UcliToolResult.Fail($"Limits configuration is only supported on HingeJoint, not {joint.GetType().Name}.");
            var value = hinge.limits;
            if (limits["min"] != null) value.min = limits["min"].Value<float>();
            if (limits["max"] != null) value.max = limits["max"].Value<float>();
            if (limits["bounciness"] != null) value.bounciness = limits["bounciness"].Value<float>();
            hinge.limits = value;
            hinge.useLimits = true;
            configured.Add("limits");
            return null;
        }

        private static UcliToolResult ApplySpring(Component joint, JObject spring, JArray configured)
        {
            if (spring == null) return null;
            if (joint is HingeJoint hinge)
            {
                var value = hinge.spring;
                if (spring["spring"] != null) value.spring = spring["spring"].Value<float>();
                if (spring["damper"] != null) value.damper = spring["damper"].Value<float>();
                if (spring["targetPosition"] != null) value.targetPosition = spring["targetPosition"].Value<float>();
                hinge.spring = value;
                hinge.useSpring = true;
            }
            else if (joint is SpringJoint springJoint)
            {
                if (spring["spring"] != null) springJoint.spring = spring["spring"].Value<float>();
                if (spring["damper"] != null) springJoint.damper = spring["damper"].Value<float>();
                if (spring["targetPosition"] != null) springJoint.minDistance = spring["targetPosition"].Value<float>();
            }
            else
            {
                return UcliToolResult.Fail($"Spring configuration is only supported on HingeJoint/SpringJoint, not {joint.GetType().Name}.");
            }
            configured.Add("spring");
            return null;
        }

        private static UcliToolResult ApplyDrive(Component joint, JObject drive, JArray configured)
        {
            if (drive == null) return null;
            if (!(joint is ConfigurableJoint configurable)) return UcliToolResult.Fail($"Drive configuration is only supported on ConfigurableJoint, not {joint.GetType().Name}.");
            if (drive["xDrive"] is JObject x)
            {
                var value = configurable.xDrive;
                if (x["positionSpring"] != null) value.positionSpring = x["positionSpring"].Value<float>();
                if (x["positionDamper"] != null) value.positionDamper = x["positionDamper"].Value<float>();
                if (x["maximumForce"] != null) value.maximumForce = x["maximumForce"].Value<float>();
                configurable.xDrive = value;
            }
            configured.Add("drive");
            return null;
        }

        /// <summary>Sets the given fields on the joint; one that does not exist or does not take the value is skipped with a console warning.</summary>
        private static void SetProperties(Component joint, JObject properties)
        {
            if (properties == null) return;
            foreach (var error in PropertyWriter.Apply(joint, properties)) Debug.LogWarning($"[ucli phys] {error}");
        }
    }
}
