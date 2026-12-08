using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `vfx particle-*`: a ParticleSystem's modules, bursts, playback and info. A setter reads only the keys it knows, in
    /// any spelling, and answers which ones it changed; a key it does not know is ignored.
    /// </summary>
    internal static class ParticleOps
    {
        private const float DefaultStartSize = 0.1f;
        private const float DefaultStartSpeed = 1f;
        private const float DefaultStartLifetime = 2f;
        private const int DefaultMaxParticles = 100;
        private const float DefaultRate = 20f;
        private const float DefaultShapeRadius = 0.25f;
        private const int DefaultBurstCount = 30;

        // ---- create, info ----

        /// <summary>`target` (name, path or id; made when missing), position, rotation, scale, playOnAwake, looping -> a ParticleSystem with a working material.</summary>
        public static UcliToolResult Create(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            if (string.IsNullOrWhiteSpace(target)) return UcliToolResult.Fail("target is required for particle_create");

            var go = TargetResolver.FindTarget(target, ParamReader.TextOf(p, "searchMethod"));
            if (go == null)
            {
                var slash = target.LastIndexOf('/');
                var name = slash >= 0 && slash < target.Length - 1 ? target.Substring(slash + 1) : target;
                go = new GameObject(name);
                if (!EditorApplication.isPlaying) Undo.RegisterCreatedObjectUndo(go, $"Create {name}");
            }
            var position = VfxTargets.Get(p, "position");
            if (position != null) go.transform.position = VfxValues.Vector3Of(position);
            var rotation = VfxTargets.Get(p, "rotation");
            if (rotation != null) go.transform.eulerAngles = VfxValues.Vector3Of(rotation);
            var scale = VfxTargets.Get(p, "scale");
            if (scale != null) go.transform.localScale = VfxValues.Vector3Of(scale);

            var system = go.GetComponent<ParticleSystem>();
            if (system == null)
            {
                system = go.AddComponent<ParticleSystem>();
                ApplySensibleDefaults(system);
            }
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            if (renderer != null) VfxRenderers.EnsureMaterial(renderer);

            var main = system.main;
            var playOnAwake = VfxTargets.Get(p, "playOnAwake");
            if (playOnAwake != null) main.playOnAwake = VfxValues.Bool(playOnAwake);
            var looping = VfxTargets.Get(p, "looping");
            if (looping != null) main.loop = VfxValues.Bool(looping);

            EditorUtility.SetDirty(go);
            if (!EditorApplication.isPlaying) EditorSceneManager.MarkSceneDirty(go.scene.IsValid() ? go.scene : EditorSceneManager.GetActiveScene());
            return UcliToolResult.Ok(null, $"ParticleSystem ready on '{go.name}'");
        }

        /// <summary>`target` -> state, main, emission, shape and renderer settings.</summary>
        public static UcliToolResult GetInfo(JObject p)
        {
            if (!VfxTargets.TryFind<ParticleSystem>(p, out var system, out var failure)) return failure;
            var main = system.main;
            var emission = system.emission;
            var shape = system.shape;
            var renderer = system.GetComponent<ParticleSystemRenderer>();
            var info = new JObject
            {
                ["gameObject"] = system.gameObject.name,
                ["isPlaying"] = system.isPlaying,
                ["isPaused"] = system.isPaused,
                ["particleCount"] = system.particleCount,
                ["main"] = new JObject
                {
                    ["duration"] = main.duration,
                    ["looping"] = main.loop,
                    ["startLifetime"] = Describe(main.startLifetime),
                    ["startSpeed"] = Describe(main.startSpeed),
                    ["startSize"] = Describe(main.startSize),
                    ["gravityModifier"] = Describe(main.gravityModifier),
                    ["simulationSpace"] = main.simulationSpace.ToString(),
                    ["maxParticles"] = main.maxParticles,
                },
                ["emission"] = new JObject
                {
                    ["enabled"] = emission.enabled,
                    ["rateOverTime"] = Describe(emission.rateOverTime),
                    ["burstCount"] = emission.burstCount,
                },
                ["shape"] = new JObject
                {
                    ["enabled"] = shape.enabled,
                    ["shapeType"] = shape.shapeType.ToString(),
                    ["radius"] = shape.radius,
                    ["angle"] = shape.angle,
                },
                ["renderer"] = renderer == null ? JValue.CreateNull() : DescribeRenderer(renderer),
            };
            return UcliToolResult.Ok(info);
        }

        // ---- modules ----

        /// <summary>duration, looping, prewarm, startDelay, startLifetime, startSpeed, startSize, startRotation, startColor, gravityModifier, simulationSpace, scalingMode, playOnAwake, maxParticles.</summary>
        public static UcliToolResult SetMain(JObject p)
        {
            if (!VfxTargets.TryFind<ParticleSystem>(p, out var system, out var failure)) return failure;
            VfxRenderers.EnsureMaterial(system.GetComponent<ParticleSystemRenderer>());

            var wasPlaying = system.isPlaying;
            var restart = VfxTargets.Get(p, "duration") != null && wasPlaying;
            if (restart) system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            Undo.RecordObject(system, "Set ParticleSystem Main");
            var main = system.main;
            var changes = new List<string>();
            var duration = VfxTargets.Get(p, "duration");
            if (duration != null) { main.duration = VfxValues.Float(duration); changes.Add("duration"); }
            var looping = VfxTargets.Get(p, "looping");
            if (looping != null) { main.loop = VfxValues.Bool(looping); changes.Add("looping"); }
            var prewarm = VfxTargets.Get(p, "prewarm");
            if (prewarm != null) { main.prewarm = VfxValues.Bool(prewarm); changes.Add("prewarm"); }
            var startDelay = VfxTargets.Get(p, "startDelay");
            if (startDelay != null) { main.startDelay = VfxValues.MinMaxCurveOf(startDelay, 0f); changes.Add("startDelay"); }
            var startLifetime = VfxTargets.Get(p, "startLifetime");
            if (startLifetime != null) { main.startLifetime = VfxValues.MinMaxCurveOf(startLifetime, 5f); changes.Add("startLifetime"); }
            var startSpeed = VfxTargets.Get(p, "startSpeed");
            if (startSpeed != null) { main.startSpeed = VfxValues.MinMaxCurveOf(startSpeed, 5f); changes.Add("startSpeed"); }
            var startSize = VfxTargets.Get(p, "startSize");
            if (startSize != null) { main.startSize = VfxValues.MinMaxCurveOf(startSize, 1f); changes.Add("startSize"); }
            var startRotation = VfxTargets.Get(p, "startRotation");
            if (startRotation != null) { main.startRotation = VfxValues.MinMaxCurveOf(startRotation, 0f); changes.Add("startRotation"); }
            var startColor = VfxTargets.Get(p, "startColor");
            if (startColor != null) { main.startColor = VfxValues.MinMaxGradientOf(startColor); changes.Add("startColor"); }
            var gravity = VfxTargets.Get(p, "gravityModifier");
            if (gravity != null) { main.gravityModifier = VfxValues.MinMaxCurveOf(gravity, 0f); changes.Add("gravityModifier"); }
            if (VfxRenderers.TryEnum<ParticleSystemSimulationSpace>(p, "simulationSpace", out var space)) { main.simulationSpace = space; changes.Add("simulationSpace"); }
            if (VfxRenderers.TryEnum<ParticleSystemScalingMode>(p, "scalingMode", out var scaling)) { main.scalingMode = scaling; changes.Add("scalingMode"); }
            var playOnAwake = VfxTargets.Get(p, "playOnAwake");
            if (playOnAwake != null) { main.playOnAwake = VfxValues.Bool(playOnAwake); changes.Add("playOnAwake"); }
            var maxParticles = VfxTargets.Get(p, "maxParticles");
            if (maxParticles != null) { main.maxParticles = VfxValues.Int(maxParticles); changes.Add("maxParticles"); }

            EditorUtility.SetDirty(system);
            if (restart)
            {
                system.Play(true);
                changes.Add("(restarted after duration change)");
            }
            return VfxTargets.Updated(changes);
        }

        /// <summary>enabled, rateOverTime, rateOverDistance.</summary>
        public static UcliToolResult SetEmission(JObject p)
        {
            if (!Open(p, "Set ParticleSystem Emission", out var system, out var failure)) return failure;
            var emission = system.emission;
            var changes = new List<string>();
            var enabled = VfxTargets.Get(p, "enabled");
            if (enabled != null) { emission.enabled = VfxValues.Bool(enabled); changes.Add("enabled"); }
            var overTime = VfxTargets.Get(p, "rateOverTime");
            if (overTime != null) { emission.rateOverTime = VfxValues.MinMaxCurveOf(overTime, 10f); changes.Add("rateOverTime"); }
            var overDistance = VfxTargets.Get(p, "rateOverDistance");
            if (overDistance != null) { emission.rateOverDistance = VfxValues.MinMaxCurveOf(overDistance, 0f); changes.Add("rateOverDistance"); }
            EditorUtility.SetDirty(system);
            return VfxTargets.Updated(changes, "Updated emission");
        }

        /// <summary>enabled, shapeType, radius, radiusThickness, angle, arc, position, rotation, scale.</summary>
        public static UcliToolResult SetShape(JObject p)
        {
            if (!Open(p, "Set ParticleSystem Shape", out var system, out var failure)) return failure;
            var shape = system.shape;
            var changes = new List<string>();
            var enabled = VfxTargets.Get(p, "enabled");
            if (enabled != null) { shape.enabled = VfxValues.Bool(enabled); changes.Add("enabled"); }
            if (VfxRenderers.TryEnum<ParticleSystemShapeType>(p, "shapeType", out var type)) { shape.shapeType = type; changes.Add("shapeType"); }
            var radius = VfxTargets.Get(p, "radius");
            if (radius != null) { shape.radius = VfxValues.Float(radius); changes.Add("radius"); }
            var thickness = VfxTargets.Get(p, "radiusThickness");
            if (thickness != null) { shape.radiusThickness = VfxValues.Float(thickness); changes.Add("radiusThickness"); }
            var angle = VfxTargets.Get(p, "angle");
            if (angle != null) { shape.angle = VfxValues.Float(angle); changes.Add("angle"); }
            var arc = VfxTargets.Get(p, "arc");
            if (arc != null) { shape.arc = VfxValues.Float(arc); changes.Add("arc"); }
            var position = VfxTargets.Get(p, "position");
            if (position != null) { shape.position = VfxValues.Vector3Of(position); changes.Add("position"); }
            var rotation = VfxTargets.Get(p, "rotation");
            if (rotation != null) { shape.rotation = VfxValues.Vector3Of(rotation); changes.Add("rotation"); }
            var scale = VfxTargets.Get(p, "scale");
            if (scale != null) { shape.scale = VfxValues.Vector3Of(scale); changes.Add("scale"); }
            EditorUtility.SetDirty(system);
            return VfxTargets.Updated(changes, "Updated shape");
        }

        /// <summary>enabled, color (a color, `[r,g,b,a]` or a gradient object).</summary>
        public static UcliToolResult SetColorOverLifetime(JObject p)
        {
            if (!Open(p, "Set ParticleSystem Color Over Lifetime", out var system, out var failure)) return failure;
            var module = system.colorOverLifetime;
            var changes = new List<string>();
            var enabled = VfxTargets.Get(p, "enabled");
            if (enabled != null) { module.enabled = VfxValues.Bool(enabled); changes.Add("enabled"); }
            var color = VfxTargets.Get(p, "color");
            if (color != null) { module.color = VfxValues.MinMaxGradientOf(color); changes.Add("color"); }
            EditorUtility.SetDirty(system);
            return VfxTargets.Updated(changes);
        }

        /// <summary>enabled, separateAxes, size, sizeX, sizeY, sizeZ. Giving a size turns the module on unless `enabled` says otherwise.</summary>
        public static UcliToolResult SetSizeOverLifetime(JObject p)
        {
            if (!Open(p, "Set ParticleSystem Size Over Lifetime", out var system, out var failure)) return failure;
            var module = system.sizeOverLifetime;
            var changes = new List<string>();
            var enabled = VfxTargets.Get(p, "enabled");
            var hasSize = VfxTargets.Get(p, "size") != null || VfxTargets.Get(p, "sizeX") != null || VfxTargets.Get(p, "sizeY") != null || VfxTargets.Get(p, "sizeZ") != null;
            if (hasSize && enabled == null && !module.enabled)
            {
                module.enabled = true;
                changes.Add("enabled");
            }
            else if (enabled != null)
            {
                module.enabled = VfxValues.Bool(enabled);
                changes.Add("enabled");
            }
            var separate = VfxTargets.Get(p, "separateAxes");
            if (separate != null) { module.separateAxes = VfxValues.Bool(separate); changes.Add("separateAxes"); }
            var size = VfxTargets.Get(p, "size");
            if (size != null) { module.size = VfxValues.MinMaxCurveOf(size, 1f); changes.Add("size"); }
            var sizeX = VfxTargets.Get(p, "sizeX");
            if (sizeX != null) { module.x = VfxValues.MinMaxCurveOf(sizeX, 1f); changes.Add("sizeX"); }
            var sizeY = VfxTargets.Get(p, "sizeY");
            if (sizeY != null) { module.y = VfxValues.MinMaxCurveOf(sizeY, 1f); changes.Add("sizeY"); }
            var sizeZ = VfxTargets.Get(p, "sizeZ");
            if (sizeZ != null) { module.z = VfxValues.MinMaxCurveOf(sizeZ, 1f); changes.Add("sizeZ"); }
            EditorUtility.SetDirty(system);
            return VfxTargets.Updated(changes);
        }

        /// <summary>enabled, space, x, y, z, speedModifier.</summary>
        public static UcliToolResult SetVelocityOverLifetime(JObject p)
        {
            if (!Open(p, "Set ParticleSystem Velocity Over Lifetime", out var system, out var failure)) return failure;
            var module = system.velocityOverLifetime;
            var changes = new List<string>();
            var enabled = VfxTargets.Get(p, "enabled");
            if (enabled != null) { module.enabled = VfxValues.Bool(enabled); changes.Add("enabled"); }
            if (VfxRenderers.TryEnum<ParticleSystemSimulationSpace>(p, "space", out var space)) { module.space = space; changes.Add("space"); }
            var x = VfxTargets.Get(p, "x");
            if (x != null) { module.x = VfxValues.MinMaxCurveOf(x, 0f); changes.Add("x"); }
            var y = VfxTargets.Get(p, "y");
            if (y != null) { module.y = VfxValues.MinMaxCurveOf(y, 0f); changes.Add("y"); }
            var z = VfxTargets.Get(p, "z");
            if (z != null) { module.z = VfxValues.MinMaxCurveOf(z, 0f); changes.Add("z"); }
            var speed = VfxTargets.Get(p, "speedModifier");
            if (speed != null) { module.speedModifier = VfxValues.MinMaxCurveOf(speed, 1f); changes.Add("speedModifier"); }
            EditorUtility.SetDirty(system);
            return VfxTargets.Updated(changes);
        }

        /// <summary>enabled, strength, frequency, scrollSpeed, damping, octaveCount, quality.</summary>
        public static UcliToolResult SetNoise(JObject p)
        {
            if (!Open(p, "Set ParticleSystem Noise", out var system, out var failure)) return failure;
            var noise = system.noise;
            var changes = new List<string>();
            var enabled = VfxTargets.Get(p, "enabled");
            if (enabled != null) { noise.enabled = VfxValues.Bool(enabled); changes.Add("enabled"); }
            var strength = VfxTargets.Get(p, "strength");
            if (strength != null) { noise.strength = VfxValues.MinMaxCurveOf(strength, 1f); changes.Add("strength"); }
            var frequency = VfxTargets.Get(p, "frequency");
            if (frequency != null) { noise.frequency = VfxValues.Float(frequency); changes.Add("frequency"); }
            var scroll = VfxTargets.Get(p, "scrollSpeed");
            if (scroll != null) { noise.scrollSpeed = VfxValues.MinMaxCurveOf(scroll, 0f); changes.Add("scrollSpeed"); }
            var damping = VfxTargets.Get(p, "damping");
            if (damping != null) { noise.damping = VfxValues.Bool(damping); changes.Add("damping"); }
            var octaves = VfxTargets.Get(p, "octaveCount");
            if (octaves != null) { noise.octaveCount = VfxValues.Int(octaves); changes.Add("octaveCount"); }
            if (VfxRenderers.TryEnum<ParticleSystemNoiseQuality>(p, "quality", out var quality)) { noise.quality = quality; changes.Add("quality"); }
            EditorUtility.SetDirty(system);
            return VfxTargets.Updated(changes, "Updated noise");
        }

        /// <summary>renderMode, sortMode, min/maxParticleSize, lengthScale, velocityScale, cameraVelocityScale, normalDirection, alignment, pivot, flip, allowRoll, shadowBias, the common renderer settings, materialPath, trailMaterialPath.</summary>
        public static UcliToolResult SetRenderer(JObject p)
        {
            if (!VfxTargets.TryFind<ParticleSystem>(p, out var system, out var failure)) return failure;
            var renderer = system.GetComponent<ParticleSystemRenderer>();
            if (renderer == null) return UcliToolResult.Fail($"ParticleSystemRenderer not found on '{system.gameObject.name}'");
            VfxRenderers.EnsureMaterial(renderer);

            Undo.RecordObject(renderer, "Set ParticleSystem Renderer");
            var changes = new List<string>();
            if (VfxRenderers.TryEnum<ParticleSystemRenderMode>(p, "renderMode", out var renderMode)) { renderer.renderMode = renderMode; changes.Add("renderMode"); }
            if (VfxRenderers.TryEnum<ParticleSystemSortMode>(p, "sortMode", out var sortMode)) { renderer.sortMode = sortMode; changes.Add("sortMode"); }
            var minSize = VfxTargets.Get(p, "minParticleSize");
            if (minSize != null) { renderer.minParticleSize = VfxValues.Float(minSize); changes.Add("minParticleSize"); }
            var maxSize = VfxTargets.Get(p, "maxParticleSize");
            if (maxSize != null) { renderer.maxParticleSize = VfxValues.Float(maxSize); changes.Add("maxParticleSize"); }
            var lengthScale = VfxTargets.Get(p, "lengthScale");
            if (lengthScale != null) { renderer.lengthScale = VfxValues.Float(lengthScale); changes.Add("lengthScale"); }
            var velocityScale = VfxTargets.Get(p, "velocityScale");
            if (velocityScale != null) { renderer.velocityScale = VfxValues.Float(velocityScale); changes.Add("velocityScale"); }
            var cameraVelocity = VfxTargets.Get(p, "cameraVelocityScale");
            if (cameraVelocity != null) { renderer.cameraVelocityScale = VfxValues.Float(cameraVelocity); changes.Add("cameraVelocityScale"); }
            var normal = VfxTargets.Get(p, "normalDirection");
            if (normal != null) { renderer.normalDirection = VfxValues.Float(normal); changes.Add("normalDirection"); }
            if (VfxRenderers.TryEnum<ParticleSystemRenderSpace>(p, "alignment", out var alignment)) { renderer.alignment = alignment; changes.Add("alignment"); }
            var pivot = VfxTargets.Get(p, "pivot");
            if (pivot != null) { renderer.pivot = VfxValues.Vector3Of(pivot); changes.Add("pivot"); }
            var flip = VfxTargets.Get(p, "flip");
            if (flip != null) { renderer.flip = VfxValues.Vector3Of(flip); changes.Add("flip"); }
            var roll = VfxTargets.Get(p, "allowRoll");
            if (roll != null) { renderer.allowRoll = VfxValues.Bool(roll); changes.Add("allowRoll"); }
            var bias = VfxTargets.Get(p, "shadowBias");
            if (bias != null) { renderer.shadowBias = VfxValues.Float(bias); changes.Add("shadowBias"); }
            VfxRenderers.ApplyCommon(renderer, p, changes);

            var materialPath = VfxRenderers.MaterialPathOf(p);
            if (materialPath != null)
            {
                var material = VfxRenderers.FindMaterial(materialPath);
                if (material != null)
                {
                    renderer.sharedMaterial = material;
                    changes.Add($"material={material.name}");
                }
                else
                {
                    Debug.LogWarning($"Material not found at path: {materialPath}. Keeping existing material.");
                }
            }
            var trailPath = ParamReader.TextOf(p, "trailMaterialPath");
            if (trailPath != null)
            {
                var trailMaterial = VfxRenderers.FindMaterial(trailPath);
                if (trailMaterial != null)
                {
                    renderer.trailMaterial = trailMaterial;
                    changes.Add("trailMaterial");
                }
            }
            VfxRenderers.EnsureMaterial(renderer);
            EditorUtility.SetDirty(renderer);
            return VfxTargets.Updated(changes, "Updated renderer");
        }

        /// <summary>`module` (emission, shape, colorOverLifetime, sizeOverLifetime, velocityOverLifetime, noise, collision, trails, lights; underscores allowed), `enabled` (default true).</summary>
        public static UcliToolResult EnableModule(JObject p)
        {
            if (!VfxTargets.TryFind<ParticleSystem>(p, out var system, out var failure)) return failure;
            var module = ParamReader.TextOf(p, "module")?.ToLowerInvariant();
            var enabled = VfxValues.Bool(VfxTargets.Get(p, "enabled"), true);
            if (string.IsNullOrEmpty(module)) return UcliToolResult.Fail("Module name required");

            Undo.RecordObject(system, $"Toggle {module}");
            switch (module.Replace("_", ""))
            {
                case "emission": { var m = system.emission; m.enabled = enabled; break; }
                case "shape": { var m = system.shape; m.enabled = enabled; break; }
                case "coloroverlifetime": { var m = system.colorOverLifetime; m.enabled = enabled; break; }
                case "sizeoverlifetime": { var m = system.sizeOverLifetime; m.enabled = enabled; break; }
                case "velocityoverlifetime": { var m = system.velocityOverLifetime; m.enabled = enabled; break; }
                case "noise": { var m = system.noise; m.enabled = enabled; break; }
                case "collision": { var m = system.collision; m.enabled = enabled; break; }
                case "trails": { var m = system.trails; m.enabled = enabled; break; }
                case "lights": { var m = system.lights; m.enabled = enabled; break; }
                default: return UcliToolResult.Fail($"Unknown module: {module}");
            }
            EditorUtility.SetDirty(system);
            return UcliToolResult.Ok(null, $"Module '{module}' {(enabled ? "enabled" : "disabled")}");
        }

        // ---- playback ----

        public static UcliToolResult Play(JObject p) => Control(p, "play");

        public static UcliToolResult Stop(JObject p) => Control(p, "stop");

        public static UcliToolResult Pause(JObject p) => Control(p, "pause");

        public static UcliToolResult Restart(JObject p) => Control(p, "restart");

        public static UcliToolResult Clear(JObject p) => Control(p, "clear");

        /// <summary>`withChildren` (default true): the system and its child systems play, stop (emission only), pause, restart (cleared) or clear.</summary>
        private static UcliToolResult Control(JObject p, string action)
        {
            if (!VfxTargets.TryFind<ParticleSystem>(p, out var system, out var failure)) return failure;
            if (action == "play" || action == "restart") VfxRenderers.EnsureMaterial(system.GetComponent<ParticleSystemRenderer>());
            var withChildren = VfxValues.Bool(VfxTargets.Get(p, "withChildren"), true);
            switch (action)
            {
                case "play": system.Play(withChildren); break;
                case "stop": system.Stop(withChildren, ParticleSystemStopBehavior.StopEmitting); break;
                case "pause": system.Pause(withChildren); break;
                case "restart":
                    system.Stop(withChildren, ParticleSystemStopBehavior.StopEmittingAndClear);
                    system.Play(withChildren);
                    break;
                case "clear": system.Clear(withChildren); break;
            }
            return UcliToolResult.Ok(null, $"ParticleSystem {action}");
        }

        // ---- bursts ----

        /// <summary>time, count (or minCount and maxCount; default 30), cycles, interval, probability -> one burst appended.</summary>
        public static UcliToolResult AddBurst(JObject p)
        {
            if (!VfxTargets.TryFind<ParticleSystem>(p, out var system, out var failure)) return failure;
            VfxRenderers.EnsureMaterial(system.GetComponent<ParticleSystemRenderer>());

            Undo.RecordObject(system, "Add Burst");
            var emission = system.emission;
            var time = VfxValues.Float(VfxTargets.Get(p, "time"), 0f);
            var count = VfxTargets.Get(p, "count");
            var minCount = Mathf.Clamp(VfxValues.Int(VfxTargets.Get(p, "minCount") ?? count, DefaultBurstCount), 0, short.MaxValue);
            var maxCount = Mathf.Clamp(VfxValues.Int(VfxTargets.Get(p, "maxCount") ?? count, DefaultBurstCount), 0, short.MaxValue);
            var cycles = VfxValues.Int(VfxTargets.Get(p, "cycles"), 1);
            var interval = VfxValues.Float(VfxTargets.Get(p, "interval"), 0.01f);
            var burst = new ParticleSystem.Burst(time, (short)minCount, (short)maxCount, cycles, interval)
            {
                probability = VfxValues.Float(VfxTargets.Get(p, "probability"), 1f),
            };
            var index = emission.burstCount;
            var bursts = new ParticleSystem.Burst[index + 1];
            emission.GetBursts(bursts);
            bursts[index] = burst;
            emission.SetBursts(bursts);
            EditorUtility.SetDirty(system);
            return UcliToolResult.Ok(null, $"Added burst at t={VfxValues.Text(time)}");
        }

        public static UcliToolResult ClearBursts(JObject p)
        {
            if (!VfxTargets.TryFind<ParticleSystem>(p, out var system, out var failure)) return failure;
            Undo.RecordObject(system, "Clear Bursts");
            var emission = system.emission;
            var count = emission.burstCount;
            emission.SetBursts(new ParticleSystem.Burst[0]);
            EditorUtility.SetDirty(system);
            return UcliToolResult.Ok(null, $"Cleared {count} bursts");
        }

        // ---- shared ----

        /// <summary>The finished-look defaults of a new system: small, slow, short-lived and capped, in world space.</summary>
        internal static void ApplySensibleDefaults(ParticleSystem system)
        {
            var main = system.main;
            main.startSize = new ParticleSystem.MinMaxCurve(DefaultStartSize);
            main.startSpeed = new ParticleSystem.MinMaxCurve(DefaultStartSpeed);
            main.startLifetime = new ParticleSystem.MinMaxCurve(DefaultStartLifetime);
            main.maxParticles = DefaultMaxParticles;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = system.emission;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(DefaultRate);
            var shape = system.shape;
            shape.radius = DefaultShapeRadius;
        }

        /// <summary>The target's system with a material and an undo record, for the module setters.</summary>
        private static bool Open(JObject p, string undoName, out ParticleSystem system, out UcliToolResult failure)
        {
            if (!VfxTargets.TryFind(p, out system, out failure)) return false;
            VfxRenderers.EnsureMaterial(system.GetComponent<ParticleSystemRenderer>());
            Undo.RecordObject(system, undoName);
            return true;
        }

        /// <summary>A min-max curve as `{mode, value}`, `{mode, min, max}` or `{mode, multiplier, keys}`.</summary>
        internal static JObject Describe(ParticleSystem.MinMaxCurve curve)
        {
            switch (curve.mode)
            {
                case ParticleSystemCurveMode.TwoConstants:
                    return new JObject { ["mode"] = "two_constants", ["min"] = curve.constantMin, ["max"] = curve.constantMax };
                case ParticleSystemCurveMode.Curve:
                    return new JObject { ["mode"] = "curve", ["multiplier"] = curve.curveMultiplier, ["keys"] = Keys(curve.curve) };
                case ParticleSystemCurveMode.TwoCurves:
                    return new JObject
                    {
                        ["mode"] = "curve",
                        ["multiplier"] = curve.curveMultiplier,
                        ["keys"] = Keys(curve.curveMax),
                        ["originalMode"] = "two_curves",
                        ["curveMin"] = new JObject { ["keys"] = Keys(curve.curveMin) },
                        ["curveMax"] = new JObject { ["keys"] = Keys(curve.curveMax) },
                    };
                default:
                    return new JObject { ["mode"] = "constant", ["value"] = curve.constant };
            }
        }

        private static JArray Keys(AnimationCurve curve)
        {
            var keys = new JArray();
            if (curve == null) return keys;
            foreach (var key in curve.keys)
            {
                keys.Add(new JObject { ["time"] = key.time, ["value"] = key.value, ["inTangent"] = key.inTangent, ["outTangent"] = key.outTangent });
            }
            return keys;
        }

        private static JObject DescribeRenderer(ParticleSystemRenderer renderer)
        {
            var info = new JObject
            {
                ["renderMode"] = renderer.renderMode.ToString(),
                ["sortMode"] = renderer.sortMode.ToString(),
                ["material"] = VfxRenderers.NameOrNull(renderer.sharedMaterial),
                ["trailMaterial"] = VfxRenderers.NameOrNull(renderer.trailMaterial),
                ["minParticleSize"] = renderer.minParticleSize,
                ["maxParticleSize"] = renderer.maxParticleSize,
            };
            VfxRenderers.AddCommonInfo(info, renderer);
            return info;
        }
    }
}
