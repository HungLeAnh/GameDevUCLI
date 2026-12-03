using NUnit.Framework;
using UnityEngine;

namespace Ucli.Tests
{
    public class ShotOpTests
    {
        private static Texture2D Source(int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            var pixels = new Color32[width * height];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = new Color32((byte)(i % 255), 90, 200, 255);
            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        private static int LiveRenderTextures() => Resources.FindObjectsOfTypeAll<RenderTexture>().Length;

        private static int LiveTextures() => Resources.FindObjectsOfTypeAll<Texture2D>().Length;

        [Test]
        public void TheFullScreenIsScaledDownToMaxWidthKeepingTheAspect()
        {
            var plan = ShotOp.PlanFor(1080, 1920, null, 540);

            Assert.AreEqual(540, plan.Width);
            Assert.AreEqual(960, plan.Height);
            Assert.AreEqual(new Vector2(1f, 1f), plan.UvScale);
            Assert.AreEqual(Vector2.zero, plan.UvOffset);
        }

        [Test]
        public void AScreenNarrowerThanMaxWidthIsNotUpscaled()
        {
            var plan = ShotOp.PlanFor(400, 300, null, 540);

            Assert.AreEqual(400, plan.Width);
            Assert.AreEqual(300, plan.Height);
        }

        [Test]
        public void ACropMapsToTheMatchingUvWindow()
        {
            var plan = ShotOp.PlanFor(1000, 2000, new Rect(100, 500, 400, 800), 200);

            Assert.AreEqual(200, plan.Width);
            Assert.AreEqual(400, plan.Height);
            Assert.AreEqual(0.4f, plan.UvScale.x, 1e-5f);
            Assert.AreEqual(0.4f, plan.UvScale.y, 1e-5f);
            Assert.AreEqual(0.1f, plan.UvOffset.x, 1e-5f);
            Assert.AreEqual(0.25f, plan.UvOffset.y, 1e-5f);
        }

        [Test]
        public void ACropPartlyOffscreenIsClippedToTheScreen()
        {
            var plan = ShotOp.PlanFor(1000, 1000, new Rect(-100, 900, 300, 300), 1000);

            Assert.AreEqual(200, plan.Width);
            Assert.AreEqual(100, plan.Height);
            Assert.AreEqual(0f, plan.UvOffset.x, 1e-5f);
            Assert.AreEqual(0.9f, plan.UvOffset.y, 1e-5f);
        }

        [Test]
        public void ACropEntirelyOffscreenIsRefused()
        {
            var ex = Assert.Throws<AgentOpException>(() => ShotOp.PlanFor(1000, 1000, new Rect(2000, 0, 50, 50), 540));

            StringAssert.Contains("offscreen", ex.Message);
        }

        [Test]
        public void EncodeGivesAJpegOfThePlannedSize()
        {
            var source = Source(200, 100);
            var decoded = new Texture2D(2, 2);
            try
            {
                var jpg = ShotOp.Encode(source, ShotOp.PlanFor(200, 100, null, 100), 70);

                Assert.IsTrue(decoded.LoadImage(jpg));
                Assert.AreEqual(100, decoded.width);
                Assert.AreEqual(50, decoded.height);
            }
            finally
            {
                Object.DestroyImmediate(decoded);
                Object.DestroyImmediate(source);
            }
        }

        [Test]
        public void EncodeLeavesNoTemporaryTexturesBehind()
        {
            var source = Source(64, 64);
            var renderTexturesBefore = LiveRenderTextures();
            var texturesBefore = LiveTextures();
            var activeBefore = RenderTexture.active;
            try
            {
                ShotOp.Encode(source, ShotOp.PlanFor(64, 64, null, 32), 70);

                Assert.AreEqual(renderTexturesBefore, LiveRenderTextures());
                Assert.AreEqual(texturesBefore, LiveTextures());
                Assert.AreSame(activeBefore, RenderTexture.active);
            }
            finally
            {
                Object.DestroyImmediate(source);
            }
        }
    }
}
