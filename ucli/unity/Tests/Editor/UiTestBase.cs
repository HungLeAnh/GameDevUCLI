using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ucli.Tests
{
    /// <summary>
    /// Builds uGUI canvases in the scratch scene for each test and destroys them afterwards.
    /// Elements are 100x100 by default, anchored at the canvas centre.
    /// </summary>
    public abstract class UiTestBase : SceneTestBase
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void DestroyUi()
        {
            foreach (var created in _created)
                if (created) UnityEngine.Object.DestroyImmediate(created);
            _created.Clear();
        }

        protected Canvas MakeCanvas(string name, int order = 0)
        {
            var host = new GameObject(name, typeof(RectTransform));
            _created.Add(host);
            var canvas = host.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            return canvas;
        }

        protected static RectTransform MakeRect(Component parent, string name, float size = 100)
        {
            var host = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)host.transform;
            rect.SetParent(parent.transform, false);
            rect.sizeDelta = new Vector2(size, size);
            return rect;
        }

        protected static Button MakeButton(Component parent, string name, string label = null)
        {
            var rect = MakeRect(parent, name);
            rect.gameObject.AddComponent<Image>();
            var button = rect.gameObject.AddComponent<Button>();
            if (label != null) MakeText(rect, "Label", label);
            return button;
        }

        protected static Text MakeText(Component parent, string name, string text)
        {
            var label = MakeRect(parent, name).gameObject.AddComponent<Text>();
            label.text = text;
            return label;
        }

        protected static TextMeshProUGUI MakeTmpText(Component parent, string name, string text)
        {
            var label = MakeRect(parent, name).gameObject.AddComponent<TextMeshProUGUI>();
            label.text = text;
            return label;
        }

        protected static T MakeClickable<T>(Component parent, string name) where T : Component
        {
            return MakeRect(parent, name).gameObject.AddComponent<T>();
        }

        protected static UiScan Scan(bool all = false, bool textOnly = false, string under = null)
        {
            return UiScanner.Scan(new UiScanOptions { All = all, TextOnly = textOnly, Under = under });
        }

        protected static Image MakeImage(Component parent, string name, float size = 100)
        {
            return MakeRect(parent, name, size).gameObject.AddComponent<Image>();
        }

        /// <summary>
        /// A stand-in for the EventSystem's raycast (which cannot run in edit mode): the first of these graphics,
        /// listed topmost first, whose rect contains the point; null when none does.
        /// </summary>
        protected static Func<Vector2, GameObject> TopmostOf(params Graphic[] topmostFirst)
        {
            return point => topmostFirst
                .FirstOrDefault(g => g.raycastTarget && RectTransformUtility.RectangleContainsScreenPoint(g.rectTransform, point, null))
                ?.gameObject;
        }

        protected static UiScan ScanWithRaycast(Func<Vector2, GameObject> topHitAt, bool all = false)
        {
            return UiScanner.Scan(new UiScanOptions { All = all, TopHitAt = topHitAt });
        }
    }
}
