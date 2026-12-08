using System;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `phys simulate-step`: advances the physics by 1..100 steps in the Editor and reports the bodies that moved
    /// (or the one named by `target`). 3D physics is put in Script mode for the steps and back afterwards.
    /// </summary>
    internal static class SimulateOps
    {
        public const int MaxSteps = 100;
        public const int MaxBodies = 50;

        /// <summary>`dimension`, `steps` (default 1), `step_size` (default the fixed timestep), `target`, `search_method`.</summary>
        public static UcliToolResult Step(JObject p)
        {
            var dimension = PhysicsParams.Dimension(p);
            var steps = Mathf.Clamp(ParamReader.IntOf(p, "steps") ?? 1, 1, MaxSteps);
            var stepSize = PhysicsParams.Float(p, "step_size") ?? Time.fixedDeltaTime;
            if (dimension != PhysicsParams.Dim3D && dimension != PhysicsParams.Dim2D) return UcliToolResult.Fail(PhysicsParams.InvalidDimension(dimension));
            var is2D = dimension == PhysicsParams.Dim2D;

            if (is2D)
            {
                Physics2D.SyncTransforms();
                for (var i = 0; i < steps; i++) Physics2D.Simulate(stepSize);
            }
            else
            {
                Physics.SyncTransforms();
                var previous = Physics.simulationMode;
                var settings = DynamicsSettings();
                var settingsWereDirty = settings != null && EditorUtility.IsDirty(settings);
                Physics.simulationMode = SimulationMode.Script;
                try
                {
                    for (var i = 0; i < steps; i++) Physics.Simulate(stepSize);
                }
                finally
                {
                    Physics.simulationMode = previous;
                    // Switching the mode marks DynamicsManager.asset dirty although it ends as it was: without this,
                    // the next save re-serialises the project's settings file.
                    if (settings != null && !settingsWereDirty) EditorUtility.ClearDirty(settings);
                }
            }

            var target = ParamReader.TextOf(p, "target");
            var bodies = string.IsNullOrEmpty(target) ? ActiveBodies(is2D) : TargetBody(p, is2D);
            return UcliToolResult.Ok(
                new JObject { ["steps_executed"] = steps, ["step_size"] = stepSize, ["dimension"] = dimension, ["rigidbodies"] = bodies },
                $"Executed {steps} physics step(s) ({dimension.ToUpperInvariant()}, step_size={stepSize.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)}s).");
        }

        private static UnityEngine.Object DynamicsSettings()
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/DynamicsManager.asset");
            return assets != null && assets.Length > 0 ? assets[0] : null;
        }

        private static JArray TargetBody(JObject p, bool is2D)
        {
            var bodies = new JArray();
            var go = PhysicsParams.FindTarget(p);
            if (go == null) return bodies;
            if (is2D)
            {
                var body = go.GetComponent<Rigidbody2D>();
                if (body != null) bodies.Add(Describe(go, body));
            }
            else
            {
                var body = go.GetComponent<Rigidbody>();
                if (body != null) bodies.Add(Describe(go, body));
            }
            return bodies;
        }

        /// <summary>Awake, non-static, non-kinematic bodies of the open scenes' active objects, up to <see cref="MaxBodies"/>.</summary>
        private static JArray ActiveBodies(bool is2D)
        {
            var bodies = new JArray();
            foreach (var go in TargetResolver.AllObjects(false))
            {
                if (bodies.Count >= MaxBodies) break;
                if (is2D)
                {
                    var body = go.GetComponent<Rigidbody2D>();
                    if (body != null && body.bodyType != RigidbodyType2D.Static && !body.IsSleeping()) bodies.Add(Describe(go, body));
                }
                else
                {
                    var body = go.GetComponent<Rigidbody>();
                    if (body != null && !body.isKinematic && !body.IsSleeping()) bodies.Add(Describe(go, body));
                }
            }
            return bodies;
        }

        private static JObject Describe(GameObject go, Rigidbody body) => new JObject
        {
            ["name"] = go.name,
            ["instanceID"] = ObjectIds.Of(go),
            ["position"] = PhysicsParams.Vec(body.position),
#if UNITY_6000_0_OR_NEWER
            ["velocity"] = PhysicsParams.Vec(body.linearVelocity),
#else
            ["velocity"] = PhysicsParams.Vec(body.velocity),
#endif
            ["angularVelocity"] = PhysicsParams.Vec(body.angularVelocity),
        };

        private static JObject Describe(GameObject go, Rigidbody2D body) => new JObject
        {
            ["name"] = go.name,
            ["instanceID"] = ObjectIds.Of(go),
            ["position"] = PhysicsParams.Vec(body.position),
#if UNITY_6000_0_OR_NEWER
            ["velocity"] = PhysicsParams.Vec(body.linearVelocity),
#else
            ["velocity"] = PhysicsParams.Vec(body.velocity),
#endif
            ["angularVelocity"] = body.angularVelocity,
        };
    }
}
