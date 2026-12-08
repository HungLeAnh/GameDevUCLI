using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `anim clip-create-preset`: a ready-made looping motion (bounce, rotate, pulse, ...) written as curves into a new
    /// clip. Position presets are relative to <c>offset</c>, which is the target's local position unless `offset` is given.
    /// </summary>
    internal static class ClipPresets
    {
        public static readonly string[] Names =
            { "bounce", "rotate", "pulse", "fade", "shake", "hover", "spin", "sway", "bob", "wiggle", "blink", "slide_in", "elastic", "grow", "shrink" };

        private const string Position = "localPosition";
        private const string Euler = "localEulerAngles";
        private const string Scale = "localScale";

        /// <summary>`clipPath`, `preset`, `duration` (1), `amplitude` (1), `loop` (true), optional `target` and `offset` [x,y,z].</summary>
        public static UcliToolResult Create(JObject p)
        {
            if (!AnimationAssets.TryPath(p, "clipPath", AnimationAssets.ClipExtension,
                    "'clipPath' is required (e.g. 'Assets/Animations/Bounce.anim')", out var path, out var failure)) return failure;
            var preset = ParamReader.TextOf(p, "preset")?.ToLowerInvariant();
            if (string.IsNullOrEmpty(preset)) return UcliToolResult.Fail($"'preset' is required. Valid: {string.Join(", ", Names)}");

            var duration = AnimationParams.Float(p, "duration") ?? 1f;
            var amplitude = AnimationParams.Float(p, "amplitude") ?? 1f;
            var loop = ParamReader.FlagOf(p, "loop") ?? true;
            if (!TryOffset(p, out var offset, out failure)) return failure;

            if (!Names.Contains(preset)) return UcliToolResult.Fail($"Unknown preset '{preset}'. Valid: {string.Join(", ", Names)}");
            AnimationAssets.EnsureFolderOf(path);
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(path) != null)
            {
                return UcliToolResult.Fail($"AnimationClip already exists at '{path}'. Delete it first or use a different path.");
            }

            var clip = new AnimationClip { name = Path.GetFileNameWithoutExtension(path), frameRate = 60f };
            ClipOps.ApplyLoopSettings(clip, loop, duration);
            Build(clip, preset, duration, amplitude, offset);
            AssetDatabase.CreateAsset(clip, path);
            AssetDatabase.SaveAssetIfDirty(clip);

            var suffix = offset != Vector3.zero ? $" (offset: {offset})" : "";
            return UcliToolResult.Ok(new JObject
            {
                ["path"] = path,
                ["name"] = clip.name,
                ["preset"] = preset,
                ["duration"] = duration,
                ["amplitude"] = amplitude,
                ["isLooping"] = loop,
                ["offset"] = new JObject { ["x"] = offset.x, ["y"] = offset.y, ["z"] = offset.z },
                ["curveCount"] = AnimationUtility.GetCurveBindings(clip).Length,
            }, $"Created '{preset}' preset clip at '{path}'{suffix}");
        }

        /// <summary>Writes the preset's curves into the clip; an unknown name writes nothing.</summary>
        internal static void Build(AnimationClip clip, string preset, float duration, float amplitude, Vector3 offset)
        {
            var quarter = duration * 0.25f;
            var half = duration * 0.5f;
            switch (preset)
            {
                case "bounce":
                    Curve(clip, Position, "y", Key(0, offset.y), Key(half * 0.5f, offset.y + amplitude), Key(half, offset.y),
                        Key(half + half * 0.5f, offset.y + amplitude), Key(duration, offset.y));
                    break;
                case "rotate":
                    Curve(clip, Euler, "y", Linear(0, 0, duration, 360f * amplitude));
                    break;
                case "spin":
                    Curve(clip, Euler, "z", Linear(0, 0, duration, 360f * amplitude));
                    break;
                case "pulse":
                    Uniform(clip, Key(0, 1), Key(half, 1f + amplitude * 0.5f), Key(duration, 1));
                    break;
                case "fade":
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(CanvasGroup), "m_Alpha"),
                        new AnimationCurve(Key(0, 1), Key(duration, 0)));
                    break;
                case "shake":
                    Shake(clip, duration, amplitude, offset);
                    break;
                case "hover":
                    Curve(clip, Position, "y", Key(0, offset.y), Key(quarter, offset.y + amplitude * 0.5f), Key(quarter * 2f, offset.y),
                        Key(quarter * 3f, offset.y - amplitude * 0.5f), Key(duration, offset.y));
                    break;
                case "sway":
                    Curve(clip, Euler, "z", Key(0, 0), Key(quarter, amplitude), Key(quarter * 2f, 0), Key(quarter * 3f, -amplitude), Key(duration, 0));
                    break;
                case "bob":
                    Curve(clip, Position, "z", Key(0, offset.z), Key(quarter, offset.z + amplitude * 0.5f), Key(quarter * 2f, offset.z),
                        Key(quarter * 3f, offset.z - amplitude * 0.5f), Key(duration, offset.z));
                    break;
                case "wiggle":
                    Wiggle(clip, duration, amplitude);
                    break;
                case "blink":
                    Uniform(clip, Key(0, 1), Key(half, 0.05f), Key(duration, 1));
                    break;
                case "slide_in":
                    Curve(clip, Position, "x", Linear(0, offset.x - amplitude, duration, offset.x));
                    break;
                case "elastic":
                    var third = duration / 3f;
                    Uniform(clip, Key(0, 1), Key(third, 1f + amplitude * 1.2f), Key(third * 2f, 1f + amplitude * 0.8f), Key(duration, 1));
                    break;
                case "grow":
                    Uniform(clip, Key(0, Mathf.Clamp01(1f - Mathf.Max(0f, amplitude))), Key(duration, 1));
                    break;
                case "shrink":
                    Uniform(clip, Key(0, 1), Key(duration, Mathf.Clamp01(1f - Mathf.Max(0f, amplitude))));
                    break;
            }
        }

        private static bool TryOffset(JObject p, out Vector3 offset, out UcliToolResult failure)
        {
            failure = null;
            offset = Vector3.zero;
            var target = ParamReader.TextOf(p, "target");
            if (!string.IsNullOrEmpty(target))
            {
                var go = TargetResolver.FindTarget(target, ParamReader.TextOf(p, "searchMethod"));
                if (go != null) offset = go.transform.localPosition;
            }
            if (!ParamReader.TryVector3(ParamReader.Structured(p, "offset"), out var given, out var error))
            {
                failure = UcliToolResult.Fail(error);
                return false;
            }
            if (given.HasValue) offset = given.Value;
            return true;
        }

        private static Keyframe Key(float time, float value) => new Keyframe(time, value);

        /// <summary>Two keys joined by a straight line (matching tangents), so the motion is even.</summary>
        private static Keyframe[] Linear(float t0, float v0, float t1, float v1)
        {
            var slope = (v1 - v0) / (t1 - t0);
            return new[] { new Keyframe(t0, v0, slope, slope), new Keyframe(t1, v1, slope, slope) };
        }

        private static void Curve(AnimationClip clip, string property, string axis, params Keyframe[] keys) =>
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Transform), property + "." + axis), new AnimationCurve(keys));

        private static void Uniform(AnimationClip clip, params Keyframe[] keys)
        {
            foreach (var axis in new[] { "x", "y", "z" }) Curve(clip, Scale, axis, keys);
        }

        /// <summary>Eight alternating steps that fade out, ending exactly on the start position.</summary>
        private static void Shake(AnimationClip clip, float duration, float amplitude, Vector3 offset)
        {
            const int steps = 8;
            var x = new Keyframe[steps + 1];
            var z = new Keyframe[steps + 1];
            for (var i = 0; i <= steps; i++)
            {
                var decay = 1f - (float)i / steps;
                var sign = i % 2 == 0 ? 1f : -1f;
                x[i] = Key(i * (duration / steps), offset.x + sign * amplitude * decay);
                z[i] = Key(i * (duration / steps), offset.z - sign * amplitude * 0.5f * decay);
            }
            x[steps] = Key(duration, offset.x);
            z[steps] = Key(duration, offset.z);
            Curve(clip, Position, "x", x);
            Curve(clip, Position, "z", z);
        }

        private static void Wiggle(AnimationClip clip, float duration, float amplitude)
        {
            const int steps = 8;
            var keys = new Keyframe[steps + 1];
            for (var i = 0; i <= steps; i++)
            {
                var decay = 1f - (float)i / steps;
                keys[i] = Key(i * (duration / steps), (i % 2 == 0 ? 1f : -1f) * amplitude * decay);
            }
            keys[steps] = Key(duration, 0);
            Curve(clip, Euler, "z", keys);
        }
    }
}
