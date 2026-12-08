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
                var failure = Step2D(steps, stepSize);
                if (failure != null) return UcliToolResult.Fail(failure);
            }
            else
            {
                Step3D(steps, stepSize);
            }

            var target = ParamReader.TextOf(p, "target");
            var bodies = string.IsNullOrEmpty(target) ? ActiveBodies(is2D) : TargetBody(p, is2D);
            return UcliToolResult.Ok(
                new JObject { ["steps_executed"] = steps, ["step_size"] = stepSize, ["dimension"] = dimension, ["rigidbodies"] = bodies },
                $"Executed {steps} physics step(s) ({dimension.ToUpperInvariant()}, step_size={stepSize.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)}s).");
        }

        /// <summary>
        /// The steps run in Script mode, then the mode goes back. Switching it marks the settings asset dirty although it
        /// ends as it was; the guard clears that, so the next save does not re-serialise the project's settings file.
        /// </summary>
        private static void Step3D(int steps, float stepSize)
        {
            Physics.SyncTransforms();
            using (new SettingsAssetGuard(SettingsAssetGuard.DynamicsManager))
            {
                var previous = Physics.simulationMode;
                Physics.simulationMode = SimulationMode.Script;
                try
                {
                    for (var i = 0; i < steps; i++) Physics.Simulate(stepSize);
                }
                finally
                {
                    Physics.simulationMode = previous;
                }
            }
        }

        /// <summary>Like <see cref="Step3D"/> for 2D; null when every step ran, else why one did not.</summary>
        private static string Step2D(int steps, float stepSize)
        {
            Physics2D.SyncTransforms();
            using (new SettingsAssetGuard(SettingsAssetGuard.Physics2DSettings))
            {
                var previous = Physics2D.simulationMode;
                Physics2D.simulationMode = SimulationMode2D.Script;
                try
                {
                    for (var i = 0; i < steps; i++)
                    {
                        if (!Physics2D.Simulate(stepSize)) return $"Physics2D.Simulate did not run step {i + 1} of {steps}.";
                    }
                    return null;
                }
                finally
                {
                    Physics2D.simulationMode = previous;
                }
            }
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
