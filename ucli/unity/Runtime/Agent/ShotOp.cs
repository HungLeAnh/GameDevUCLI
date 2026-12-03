using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli
{
    /// <summary>
    /// Screenshot of the game as a downscaled JPG. The frame comes from ScreenCapture.CaptureScreenshotAsTexture,
    /// which only works at the end of a rendered frame: a coroutine hosted by the agent waits for it, and the op
    /// (stepped by the agent's own pump) waits for that coroutine with a deadline. When the player loop is frozen
    /// (Editor unfocused, Run In Background off) the deadline fails the request with <see cref="PausedMessage"/>
    /// instead of hanging. Every texture made here is destroyed on all paths.
    /// </summary>
    internal static class ShotOp
    {
        internal const string PausedMessage =
            "game paused: Editor unfocused and Run In Background off — focus the Editor or use 'ucli cam shot'";

        private const float FrameDeadlineSeconds = 2f;
        private const int DefaultWidth = 540;
        private const int DefaultQuality = 70;
        private const int MinWidth = 16;
        private const int MaxWidth = 4096;

        /// <summary>The output size and the UV window of the source that fills it.</summary>
        internal readonly struct ShotPlan
        {
            public readonly int Width;
            public readonly int Height;
            public readonly Vector2 UvScale;
            public readonly Vector2 UvOffset;

            public ShotPlan(int width, int height, Vector2 uvScale, Vector2 uvOffset)
            {
                Width = width;
                Height = height;
                UvScale = uvScale;
                UvOffset = uvOffset;
            }
        }

        /// <summary>Crop (screen pixels, origin bottom-left; null = whole screen) clipped to the screen, scaled down to maxWidth, never up.</summary>
        internal static ShotPlan PlanFor(int sourceWidth, int sourceHeight, Rect? crop, int maxWidth)
        {
            var region = ClipToSource(crop ?? new Rect(0, 0, sourceWidth, sourceHeight), sourceWidth, sourceHeight);
            var width = Mathf.Max(1, Mathf.Min(maxWidth, Mathf.RoundToInt(region.width)));
            var height = Mathf.Max(1, Mathf.RoundToInt(region.height * width / region.width));
            var scale = new Vector2(region.width / sourceWidth, region.height / sourceHeight);
            var offset = new Vector2(region.x / sourceWidth, region.y / sourceHeight);
            return new ShotPlan(width, height, scale, offset);
        }

        private static Rect ClipToSource(Rect region, int sourceWidth, int sourceHeight)
        {
            var clipped = Rect.MinMaxRect(Mathf.Max(0, region.xMin), Mathf.Max(0, region.yMin),
                Mathf.Min(sourceWidth, region.xMax), Mathf.Min(sourceHeight, region.yMax));
            if (clipped.width < 1f || clipped.height < 1f) throw new AgentOpException("the area to capture is offscreen");
            return clipped;
        }

        /// <summary>Blits the planned window of source into a temporary RenderTexture, reads it back and encodes it as JPG.</summary>
        internal static byte[] Encode(Texture2D source, ShotPlan plan, int quality)
        {
            var target = new RenderTexture(plan.Width, plan.Height, 0, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            Texture2D readback = null;
            try
            {
                Graphics.Blit(source, target, plan.UvScale, plan.UvOffset);
                RenderTexture.active = target;
                readback = new Texture2D(plan.Width, plan.Height, TextureFormat.RGB24, false);
                readback.ReadPixels(new Rect(0, 0, plan.Width, plan.Height), 0, 0);
                return readback.EncodeToJPG(quality);
            }
            finally
            {
                RenderTexture.active = previous;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                if (readback) UnityEngine.Object.DestroyImmediate(readback);
            }
        }

        /// <summary>The `shot` op: validates `max_w`, `quality` and the optional `under` crop, then returns the capture coroutine.</summary>
        internal static IEnumerator Start(AgentRequest request, AgentState state)
        {
            var maxWidth = request.Params.Value<int?>("max_w") ?? DefaultWidth;
            var quality = request.Params.Value<int?>("quality") ?? DefaultQuality;
            if (maxWidth < MinWidth || maxWidth > MaxWidth) throw new AgentOpException($"max_w must be {MinWidth}..{MaxWidth}");
            if (quality < 1 || quality > 100) throw new AgentOpException("quality must be 1..100");
            return Capture(request, maxWidth, quality, CropOf(request.Params.Value<string>("under")));
        }

        /// <summary>The screen rect of the UI element at `under`; null when no crop was asked for.</summary>
        private static Rect? CropOf(string under)
        {
            if (string.IsNullOrWhiteSpace(under)) return null;
            var target = UcliScene.FindGameObject(under);
            if (!(target.transform is RectTransform rect))
                throw new AgentOpException($"{target.name} has no RectTransform to crop to");
            return ScreenGeometry.ScreenRectOf(rect);
        }

        /// <summary>Op coroutine: waits for a rendered frame, then answers `{base64, width, height, bytes}` or fails.</summary>
        internal static IEnumerator Capture(AgentRequest req, int maxW, int quality, Rect? crop)
        {
            var grab = new FrameGrab();
            if (!UcliAgent.RunAtEndOfFrame(grab.Take))
            {
                req.Fail("the agent is not running");
                yield break;
            }
            var deadline = Time.realtimeSinceStartup + FrameDeadlineSeconds;
            yield return new WaitUntil(() => grab.IsSettled || Time.realtimeSinceStartup > deadline);
            if (!grab.IsSettled)
            {
                grab.Abandon();
                req.Fail(PausedMessage);
                yield break;
            }
            Reply(req, grab, maxW, quality, crop);
        }

        private static void Reply(AgentRequest req, FrameGrab grab, int maxW, int quality, Rect? crop)
        {
            try
            {
                if (grab.Error != null)
                {
                    req.Fail(grab.Error);
                    return;
                }
                var plan = PlanFor(grab.Texture.width, grab.Texture.height, ScaleToTexture(crop, grab.Texture), maxW);
                var jpg = Encode(grab.Texture, plan, quality);
                req.Complete(new JObject
                {
                    ["base64"] = Convert.ToBase64String(jpg),
                    ["width"] = plan.Width,
                    ["height"] = plan.Height,
                    ["bytes"] = jpg.Length,
                });
            }
            catch (AgentOpException ex)
            {
                req.Fail(ex.Message);
            }
            finally
            {
                grab.Release();
            }
        }

        /// <summary>The crop is in Screen pixels; the captured texture may differ in size (render scale, editor Game view).</summary>
        private static Rect? ScaleToTexture(Rect? crop, Texture2D texture)
        {
            if (crop == null || Screen.width <= 0 || Screen.height <= 0) return crop;
            var sx = (float)texture.width / Screen.width;
            var sy = (float)texture.height / Screen.height;
            var c = crop.Value;
            return new Rect(c.x * sx, c.y * sy, c.width * sx, c.height * sy);
        }

        /// <summary>
        /// The end-of-frame half: Take runs inside the player loop's end of frame. If the op gave up first
        /// (Abandon), a late Take captures nothing, so no texture can be left behind.
        /// </summary>
        private sealed class FrameGrab
        {
            private bool _abandoned;

            public Texture2D Texture { get; private set; }
            public string Error { get; private set; }
            public bool IsSettled { get; private set; }

            public void Take()
            {
                if (_abandoned) return;
                try
                {
                    Texture = ScreenCapture.CaptureScreenshotAsTexture();
                    if (!Texture) Error = "the screen capture returned nothing";
                }
                catch (Exception ex)
                {
                    Error = $"screen capture failed: {ex.Message}";
                }
                IsSettled = true;
            }

            public void Abandon() => _abandoned = true;

            public void Release()
            {
                if (Texture) UnityEngine.Object.DestroyImmediate(Texture);
                Texture = null;
            }
        }
    }
}
