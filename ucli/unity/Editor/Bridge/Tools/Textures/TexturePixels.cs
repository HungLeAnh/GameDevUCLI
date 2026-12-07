using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Procedural pixel data for textures: patterns, gradients and noise computed into a `Color32[]` (row 0 at the bottom,
    /// as Unity's textures are), and the JSON forms of colors, palettes and pixel lists. No Unity assets are touched.
    /// </summary>
    internal static class TexturePixels
    {
        public const string Checkerboard = "checkerboard";
        public const string Stripes = "stripes";
        public const string StripesVertical = "stripes_v";
        public const string StripesHorizontal = "stripes_h";
        public const string StripesDiagonal = "stripes_diag";
        public const string Dots = "dots";
        public const string Grid = "grid";
        public const string Brick = "brick";

        private static readonly Color32[] DefaultPatternPalette = { new Color32(255, 255, 255, 255), new Color32(0, 0, 0, 255) };

        /// <summary>The default two-color ramp of gradients and noise.</summary>
        public static List<Color32> BlackToWhite() => new List<Color32> { new Color32(0, 0, 0, 255), new Color32(255, 255, 255, 255) };

        /// <summary>`[r,g,b]` or `[r,g,b,a]` with 0-255 channels; white when fewer than 3 are given.</summary>
        public static Color32 ParseColor32(JToken token)
        {
            if (!(token is JArray array) || array.Count < 3) return new Color32(255, 255, 255, 255);
            return new Color32(Channel(array[0]), Channel(array[1]), Channel(array[2]), array.Count > 3 ? Channel(array[3]) : (byte)255);
        }

        /// <summary>The color entries of a palette array; null when the token is no array or holds none.</summary>
        public static List<Color32> ParsePalette(JToken token)
        {
            if (!(token is JArray array)) return null;
            var palette = new List<Color32>();
            foreach (var item in array)
            {
                if (item is JArray color) palette.Add(ParseColor32(color));
            }
            return palette.Count > 0 ? palette : null;
        }

        public static void Fill(Color32[] pixels, Color32 color)
        {
            for (var i = 0; i < pixels.Length; i++) pixels[i] = color;
        }

        /// <summary>Paints <paramref name="pattern"/> with cells of <paramref name="size"/> pixels; an unknown pattern paints the first palette color.</summary>
        public static void Pattern(Color32[] pixels, int width, int height, string pattern, List<Color32> palette, int size)
        {
            var colors = palette == null || palette.Count == 0 ? DefaultPatternPalette : palette.ToArray();
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var index = Math.Max(0, Math.Min(PatternIndex(x, y, pattern, colors.Length, size), colors.Length - 1));
                    pixels[y * width + x] = colors[index];
                }
            }
        }

        /// <summary>A gradient through the palette along the direction of <paramref name="angleDegrees"/>.</summary>
        public static void LinearGradient(Color32[] pixels, int width, int height, List<Color32> palette, float angleDegrees)
        {
            var radians = angleDegrees * Mathf.Deg2Rad;
            var direction = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
            var spanX = Mathf.Max(1, width - 1);
            var spanY = Mathf.Max(1, height - 1);
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var projection = Vector2.Dot(new Vector2(x / (float)spanX, y / (float)spanY), direction);
                    pixels[y * width + x] = Ramp(palette, Mathf.Clamp01((projection + 1f) / 2f));
                }
            }
        }

        /// <summary>A gradient through the palette from the centre (first color) to the corners (last).</summary>
        public static void RadialGradient(Color32[] pixels, int width, int height, List<Color32> palette)
        {
            var centreX = width / 2f;
            var centreY = height / 2f;
            var farthest = Mathf.Sqrt(centreX * centreX + centreY * centreY);
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var distance = Mathf.Sqrt((x - centreX) * (x - centreX) + (y - centreY) * (y - centreY));
                    pixels[y * width + x] = Ramp(palette, Mathf.Clamp01(distance / farthest));
                }
            }
        }

        /// <summary>Fractal Perlin noise mapped through the palette; the offsets move the sampled window.</summary>
        public static void Noise(Color32[] pixels, int width, int height, List<Color32> palette, float scale, int octaves, float offsetX, float offsetY)
        {
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    float sum = 0f, amplitude = 1f, frequency = 1f, total = 0f;
                    for (var octave = 0; octave < octaves; octave++)
                    {
                        sum += Mathf.PerlinNoise((x + offsetX) * scale * frequency, (y + offsetY) * scale * frequency) * amplitude;
                        total += amplitude;
                        amplitude *= 0.5f;
                        frequency *= 2f;
                    }
                    pixels[y * width + x] = Ramp(palette, Mathf.Clamp01(sum / total));
                }
            }
        }

        /// <summary>The color at <paramref name="t"/> (0-1) along the palette, blending neighbours.</summary>
        public static Color32 Ramp(List<Color32> palette, float t)
        {
            if (palette.Count == 1 || t <= 0f) return palette[0];
            if (t >= 1f) return palette[palette.Count - 1];
            var scaled = t * (palette.Count - 1);
            var index = Mathf.FloorToInt(scaled);
            if (index >= palette.Count - 1) return palette[palette.Count - 1];
            return Color.Lerp(palette[index], palette[index + 1], scaled - index);
        }

        /// <summary>
        /// Writes pixel data into a region: a list of `[r,g,b,a]` entries in row order, or a `base64:` string of RGBA32 bytes
        /// with exactly one entry per pixel of the region. Returns a warning when the data does not fit the region.
        /// </summary>
        public static string ApplyData(Color32[] pixels, int width, int height, JToken data, int offsetX, int offsetY, int regionWidth, int regionHeight)
        {
            if (data is JArray list)
            {
                var index = 0;
                for (var y = 0; y < regionHeight && index < list.Count; y++)
                {
                    for (var x = 0; x < regionWidth && index < list.Count; x++, index++)
                    {
                        if (list[index] is JArray color) Put(pixels, width, height, offsetX + x, offsetY + y, ParseColor32(color));
                    }
                }
                var expected = regionWidth * regionHeight;
                return list.Count == expected ? null : $"Pixel array size mismatch: expected {expected} entries, got {list.Count}";
            }
            if (data == null || data.Type != JTokenType.String) return null;
            var text = data.ToString();
            var raw = Convert.FromBase64String(text.StartsWith("base64:") ? text.Substring(7) : text);
            var expectedBytes = regionWidth * regionHeight * 4;
            if (raw.Length != expectedBytes) return $"Base64 data size mismatch: expected {expectedBytes} bytes, got {raw.Length}";
            for (var i = 0; i < regionWidth * regionHeight; i++)
            {
                Put(pixels, width, height, offsetX + i % regionWidth, offsetY + i / regionWidth, new Color32(raw[i * 4], raw[i * 4 + 1], raw[i * 4 + 2], raw[i * 4 + 3]));
            }
            return null;
        }

        /// <summary>Fills the region (clipped to the texture) with one color.</summary>
        public static void FillRegion(Color32[] pixels, int width, int height, int x, int y, int regionWidth, int regionHeight, Color32 color)
        {
            for (var py = Math.Max(0, y); py < Math.Min(y + regionHeight, height); py++)
            {
                for (var px = Math.Max(0, x); px < Math.Min(x + regionWidth, width); px++) pixels[py * width + px] = color;
            }
        }

        private static void Put(Color32[] pixels, int width, int height, int x, int y, Color32 color)
        {
            if (x >= 0 && x < width && y >= 0 && y < height) pixels[y * width + x] = color;
        }

        private static byte Channel(JToken token) => (byte)Mathf.Clamp(token.Value<int>(), 0, 255);

        private static int PatternIndex(int x, int y, string pattern, int colors, int size)
        {
            switch ((pattern ?? "").ToLowerInvariant())
            {
                case Checkerboard: return (x / size + y / size) % 2;
                case Stripes:
                case StripesVertical: return x / size % colors;
                case StripesHorizontal: return y / size % colors;
                case StripesDiagonal: return (x + y) / size % colors;
                case Dots:
                    var dx = x % (size * 2) - size;
                    var dy = y % (size * 2) - size;
                    return dx * dx + dy * dy < size * size / 4 ? 1 : 0;
                case Grid: return x % size == 0 || y % size == 0 ? 1 : 0;
                case Brick:
                    var offset = y / size % 2 * (size / 2);
                    return (x + offset) % size == 0 || y % size == 0 ? 1 : 0;
                default: return 0;
            }
        }
    }
}
