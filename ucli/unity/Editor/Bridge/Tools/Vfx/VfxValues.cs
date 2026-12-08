using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The value shapes the vfx commands take: vectors, colors, gradients, curves and the particle system's min-max curves.
    /// A value that cannot be read gives the default the command documents, never an error (a bad color is white).
    /// </summary>
    internal static class VfxValues
    {
        /// <summary>A vector from `[x,y,z]` (extra items ignored) or `{x,y,z}`; <paramref name="fallback"/> (zero) otherwise.</summary>
        public static Vector3 Vector3Of(JToken token, Vector3 fallback = default)
        {
            token = ParamReader.Structured(token);
            if (token is JArray array && array.Count >= 3) return new Vector3(Float(array[0]), Float(array[1]), Float(array[2]));
            if (token is JObject obj && obj["x"] != null && obj["y"] != null && obj["z"] != null) return new Vector3(Float(obj["x"]), Float(obj["y"]), Float(obj["z"]));
            return fallback;
        }

        /// <summary>A vector of <paramref name="size"/> (2-4) components from an array of at least that many items or an object with x, y, (z, w).</summary>
        public static Vector4 VectorOf(JToken token, int size)
        {
            token = ParamReader.Structured(token);
            var parts = new float[4];
            if (token is JArray array && array.Count >= size)
            {
                for (var i = 0; i < size; i++) parts[i] = Float(array[i]);
            }
            else if (token is JObject obj)
            {
                var names = new[] { "x", "y", "z", "w" };
                for (var i = 0; i < size; i++)
                {
                    if (obj[names[i]] == null) return Vector4.zero;
                    parts[i] = Float(obj[names[i]]);
                }
            }
            return new Vector4(parts[0], parts[1], parts[2], parts[3]);
        }

        /// <summary>A color from the forms <see cref="ColorParsing"/> reads; white when the token is missing or unreadable.</summary>
        public static Color ColorOf(JToken token) =>
            ColorParsing.TryParse(ParamReader.Structured(token), out var color, out _) ? color : Color.white;

        /// <summary>
        /// A gradient from `{startColor, endColor[, startAlpha, endAlpha]}` or `{colorKeys:[{color,time}], alphaKeys:[{alpha,time}]}`;
        /// white to white when the token is neither. A list of keys that is empty becomes white, fully opaque.
        /// </summary>
        public static Gradient GradientOf(JToken token)
        {
            var gradient = new Gradient();
            var colors = new List<GradientColorKey>();
            var alphas = new List<GradientAlphaKey>();
            if (ParamReader.Structured(token) is JObject obj)
            {
                if (obj.ContainsKey("startColor"))
                {
                    var start = ColorOf(obj["startColor"]);
                    var end = ColorOf(obj["endColor"] ?? obj["startColor"]);
                    colors.Add(new GradientColorKey(start, 0f));
                    colors.Add(new GradientColorKey(end, 1f));
                    alphas.Add(new GradientAlphaKey(obj["startAlpha"] != null ? Float(obj["startAlpha"]) : start.a, 0f));
                    alphas.Add(new GradientAlphaKey(obj["endAlpha"] != null ? Float(obj["endAlpha"]) : end.a, 1f));
                }
                else
                {
                    if (obj["colorKeys"] is JArray colorKeys)
                    {
                        foreach (var key in colorKeys) colors.Add(new GradientColorKey(ColorOf(key["color"]), Float(key["time"], 0f)));
                    }
                    if (obj["alphaKeys"] is JArray alphaKeys)
                    {
                        foreach (var key in alphaKeys) alphas.Add(new GradientAlphaKey(Float(key["alpha"], 1f), Float(key["time"], 0f)));
                    }
                }
            }
            if (colors.Count == 0)
            {
                colors.Add(new GradientColorKey(Color.white, 0f));
                colors.Add(new GradientColorKey(Color.white, 1f));
            }
            if (alphas.Count == 0)
            {
                alphas.Add(new GradientAlphaKey(1f, 0f));
                alphas.Add(new GradientAlphaKey(1f, 1f));
            }
            gradient.SetKeys(colors.ToArray(), alphas.ToArray());
            return gradient;
        }

        /// <summary>
        /// A curve from a number (constant), `{keys:[{time,value,inTangent,outTangent}]}` or `{start,end}` / `{startValue,endValue}`;
        /// otherwise a constant <paramref name="fallback"/>.
        /// </summary>
        public static AnimationCurve CurveOf(JToken token, float fallback = 1f)
        {
            token = ParamReader.Structured(token);
            if (token != null && (token.Type == JTokenType.Float || token.Type == JTokenType.Integer)) return AnimationCurve.Constant(0f, 1f, Float(token));
            if (token is JObject obj)
            {
                if (obj["keys"] is JArray keys)
                {
                    var curve = new AnimationCurve();
                    foreach (var key in keys)
                    {
                        curve.AddKey(new Keyframe(Float(key["time"], 0f), Float(key["value"], 1f), Float(key["inTangent"], 0f), Float(key["outTangent"], 0f)));
                    }
                    return curve;
                }
                if (obj.ContainsKey("start") || obj.ContainsKey("startValue") || obj.ContainsKey("end") || obj.ContainsKey("endValue"))
                {
                    var from = obj["start"] ?? obj["startValue"];
                    var to = obj["end"] ?? obj["endValue"];
                    var curve = new AnimationCurve();
                    curve.AddKey(0f, from != null ? Float(from) : 1f);
                    curve.AddKey(1f, to != null ? Float(to) : 1f);
                    return curve;
                }
            }
            return AnimationCurve.Constant(0f, 1f, fallback);
        }

        /// <summary>A min-max curve from a number or `{mode: constant|random_between_constants|two_constants|curve, ...}`; a constant <paramref name="fallback"/> otherwise.</summary>
        public static ParticleSystem.MinMaxCurve MinMaxCurveOf(JToken token, float fallback = 1f)
        {
            token = ParamReader.Structured(token);
            if (token == null) return new ParticleSystem.MinMaxCurve(fallback);
            if (token.Type == JTokenType.Float || token.Type == JTokenType.Integer) return new ParticleSystem.MinMaxCurve(Float(token));
            if (!(token is JObject obj)) return new ParticleSystem.MinMaxCurve(fallback);
            switch ((obj["mode"]?.ToString() ?? "constant").ToLowerInvariant())
            {
                case "constant":
                    return new ParticleSystem.MinMaxCurve(Float(obj["value"], fallback));
                case "random_between_constants":
                case "two_constants":
                    return new ParticleSystem.MinMaxCurve(Float(obj["min"], 0f), Float(obj["max"], 1f));
                case "curve":
                    return new ParticleSystem.MinMaxCurve(Float(obj["multiplier"], 1f), CurveOf(obj, fallback));
                default:
                    return new ParticleSystem.MinMaxCurve(fallback);
            }
        }

        /// <summary>A min-max gradient from `[r,g,b(,a)]` or `{mode: color|two_colors|gradient, ...}`; white otherwise.</summary>
        public static ParticleSystem.MinMaxGradient MinMaxGradientOf(JToken token)
        {
            token = ParamReader.Structured(token);
            if (token is JArray array && array.Count >= 3) return new ParticleSystem.MinMaxGradient(ColorOf(array));
            if (token is JObject obj)
            {
                switch ((obj["mode"]?.ToString() ?? "color").ToLowerInvariant())
                {
                    case "color":
                        return new ParticleSystem.MinMaxGradient(ColorOf(obj["color"]));
                    case "two_colors":
                        return new ParticleSystem.MinMaxGradient(ColorOf(obj["colorMin"]), ColorOf(obj["colorMax"]));
                    case "gradient":
                        return new ParticleSystem.MinMaxGradient(GradientOf(obj));
                }
            }
            return new ParticleSystem.MinMaxGradient(Color.white);
        }

        /// <summary>A float from a number or numeric text; <paramref name="fallback"/> when the token is missing. Throws on text that is no number.</summary>
        public static float Float(JToken token, float fallback = 0f)
        {
            if (token == null || token.Type == JTokenType.Null) return fallback;
            if (token.Type == JTokenType.Float || token.Type == JTokenType.Integer) return (float)token;
            if (float.TryParse(token.ToString().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return value;
            throw new FormatException($"Could not convert '{token}' to a number.");
        }

        /// <summary>An int from a number or numeric text; <paramref name="fallback"/> when the token is missing. Throws on text that is no integer.</summary>
        public static int Int(JToken token, int fallback = 0)
        {
            if (token == null || token.Type == JTokenType.Null) return fallback;
            if (token.Type == JTokenType.Integer) return (int)token;
            if (token.Type == JTokenType.Float) return (int)Math.Round((double)token);
            if (int.TryParse(token.ToString().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) return value;
            throw new FormatException($"Could not convert '{token}' to an integer.");
        }

        /// <summary>A bool from a bool or the text true/false in any case; <paramref name="fallback"/> when the token is missing. Throws on anything else.</summary>
        public static bool Bool(JToken token, bool fallback = false)
        {
            if (token == null || token.Type == JTokenType.Null) return fallback;
            if (token.Type == JTokenType.Boolean) return (bool)token;
            if (bool.TryParse(token.ToString().Trim(), out var value)) return value;
            throw new FormatException($"Could not convert '{token}' to a bool.");
        }

        /// <summary>A float with the invariant culture, the way the replies print numbers (`0`, `1.5`).</summary>
        public static string Text(float value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
