using System.Collections.Generic;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>The pixel generators of `tex`, which need no asset.</summary>
    public class TexturePixelsTests
    {
        private static readonly Color32 Black = new Color32(0, 0, 0, 255);
        private static readonly Color32 White = new Color32(255, 255, 255, 255);

        [Test]
        public void FillSetsEveryPixel()
        {
            var pixels = new Color32[6];

            TexturePixels.Fill(pixels, new Color32(1, 2, 3, 4));

            Assert.That(pixels, Is.All.EqualTo(new Color32(1, 2, 3, 4)));
        }

        [Test]
        public void ACheckerboardAlternatesTheTwoPaletteColours()
        {
            var pixels = new Color32[16];

            TexturePixels.Pattern(pixels, 4, 4, TexturePixels.Checkerboard, new List<Color32> { Black, White }, 1);

            Assert.AreNotEqual(pixels[0], pixels[1]);
            Assert.AreEqual(pixels[0], pixels[5]);
        }

        [Test]
        public void ALinearGradientRunsFromTheFirstColourToTheLast()
        {
            var pixels = new Color32[8 * 8];

            TexturePixels.LinearGradient(pixels, 8, 8, new List<Color32> { Black, White }, 0f);

            Assert.Less(pixels[0].r, pixels[7].r);
        }

        [Test]
        public void NoiseIsDeterministicForTheSameOffsets()
        {
            var a = new Color32[16];
            var b = new Color32[16];

            TexturePixels.Noise(a, 4, 4, TexturePixels.BlackToWhite(), 0.3f, 2, 1f, 1f);
            TexturePixels.Noise(b, 4, 4, TexturePixels.BlackToWhite(), 0.3f, 2, 1f, 1f);

            CollectionAssert.AreEqual(a, b);
        }

        [Test]
        public void RampInterpolatesBetweenPaletteEntries()
        {
            var middle = TexturePixels.Ramp(new List<Color32> { Black, White }, 0.5f);

            Assert.That(middle.r, Is.InRange(120, 135));
        }

        [Test]
        public void FillRegionStaysInsideTheImage()
        {
            var pixels = new Color32[4 * 4];

            TexturePixels.FillRegion(pixels, 4, 4, 2, 2, 10, 10, White);

            Assert.AreEqual(White, pixels[3 * 4 + 3]);
            Assert.AreNotEqual(White, pixels[0]);
        }
    }
}
