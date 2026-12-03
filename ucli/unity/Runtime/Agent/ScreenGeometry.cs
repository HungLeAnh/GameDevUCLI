using UnityEngine;

namespace Ucli
{
    /// <summary>Where uGUI elements land on screen: the camera a canvas is drawn by and a RectTransform's screen bounds.</summary>
    internal static class ScreenGeometry
    {
        private static readonly Vector3[] Corners = new Vector3[4];

        /// <summary>The camera that projects a root canvas to the screen; null for Screen Space - Overlay.</summary>
        public static Camera CameraOf(Canvas root)
        {
            if (root.renderMode == RenderMode.ScreenSpaceOverlay) return null;
            if (root.worldCamera) return root.worldCamera;
            return root.renderMode == RenderMode.WorldSpace ? Camera.main : null;
        }

        /// <summary>Bounding box of the rect's corners in Unity screen pixels (origin bottom-left).</summary>
        public static Rect ScreenRectOf(RectTransform rect, Camera camera)
        {
            rect.GetWorldCorners(Corners);
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            foreach (var corner in Corners)
            {
                var point = RectTransformUtility.WorldToScreenPoint(camera, corner);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        /// <summary>Screen bounds of any RectTransform, found through its own root canvas.</summary>
        public static Rect ScreenRectOf(RectTransform rect)
        {
            var canvas = rect.GetComponentInParent<Canvas>();
            return ScreenRectOf(rect, canvas ? CameraOf(canvas.rootCanvas) : null);
        }
    }
}
